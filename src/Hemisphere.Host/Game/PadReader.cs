using Hemisphere.Data;
using Hemisphere.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>The host side of <see cref="IPadState"/>: reads the pad manager slot that menus use once per engine tick. Layouts
/// are from the game build with PE timestamp 1794591136.</summary>
internal sealed unsafe class PadReader
{
    // Pad manager: per slot, 0xC4 bytes from +0x3B0: held bits, then pressed at +8 and repeat at +0xC.
    private const int SlotSize = 0xC4;
    private const int MenuSlot = 3;
    private const int HeldOffset = 0x3B0;
    private const int PressedOffset = 0x3B8;
    private const int RepeatOffset = 0x3BC;

    // The mouse, apart from the pad slots. The game's menus read it next to their pad (menu pad vtable +0x40).
    private const int MousePressedOffset = 0x394; // bit 0: right click, which goes back
    private const int HasMouseOffset = 0x3A8;     // byte
    private const int MouseBlockOffset = 0x1BEC;  // int: the game leaves bit 0 out while it is not 0

    private const int BattleInputBlockOffset = 0x1BF1; // bool: set by the game's menus while they pause a battle

    private nint _padManager; // address of the game's pad manager pointer
    private delegate* unmanaged<uint*, byte> _isDecide;

    public bool IsInstalled { get; private set; }

    public PadInput Current { get; private set; }

    /// <summary>Raised on the game thread on frames with at least one press.</summary>
    public event Action<PadInput>? ButtonsPressed;

    public void Install(GameAddresses addresses, Framework framework)
    {
        if (!addresses.TryGet(GameAddress.PadManager, out var padManager))
        {
            Logger.Warning("No pad manager on this game version: IPadState will stay empty.");
            return;
        }

        _padManager = padManager;
        if (addresses.TryGet(GameAddress.MenuPadIsDecide, out var isDecide))
        {
            _isDecide = (delegate* unmanaged<uint*, byte>)isDecide;
        }

        framework.Update += OnUpdate;
        IsInstalled = true;
    }

    /// <summary>Whether the fighters' input is blocked, as the game's menus do while they pause a battle. Game thread.</summary>
    public bool IsBattleInputBlocked
    {
        get
        {
            var pads = _padManager == 0 ? 0 : *(nint*)_padManager;
            return pads != 0 && *(bool*)(pads + BattleInputBlockOffset);
        }

        set
        {
            var pads = _padManager == 0 ? 0 : *(nint*)_padManager;
            if (pads != 0)
            {
                *(bool*)(pads + BattleInputBlockOffset) = value;
            }
        }
    }

    /// <summary>The face button acting as decide, through the game's own check so its swap setting is honoured.</summary>
    public PadButtons Decide
    {
        get
        {
            // The game's check reads bit 13 (FaceRight), or bit 12 (FaceBottom) when its swap setting is on.
            if (_isDecide == null)
            {
                return PadButtons.FaceRight;
            }

            var bits = (uint)PadButtons.FaceRight;
            return _isDecide(&bits) != 0 ? PadButtons.FaceRight : PadButtons.FaceBottom;
        }
    }

    /// <summary>Whether the player right clicked this frame, which the game's menus take as cancel. Read as they do
    /// (+5A852D0 in 3.03). Game thread.</summary>
    public bool IsMouseBack
    {
        get
        {
            var pads = _padManager == 0 ? 0 : *(nint*)_padManager;
            return pads != 0 && *(byte*)(pads + HasMouseOffset) != 0 && *(int*)(pads + MouseBlockOffset) == 0
                && (*(uint*)(pads + MousePressedOffset) & 1) != 0;
        }
    }

    private void OnUpdate(FrameworkUpdate update)
    {
        try
        {
            Read();
        }
        catch (Exception ex)
        {
            Logger.Error("Reading the menu pad state failed.", ex);
        }
    }

    /// <summary>The menu pad as the game has it right now, also in the middle of a tick (where <see cref="Current"/> is still
    /// the value from the start of the tick). Game thread.</summary>
    public PadInput ReadNow()
    {
        var pads = _padManager == 0 ? 0 : *(nint*)_padManager;
        if (pads == 0)
        {
            return default;
        }

        var slot = pads + MenuSlot * SlotSize;
        var held = *(uint*)(slot + HeldOffset);
        return new PadInput(
            (PadButtons)held,
            (PadButtons)DropOpposites(held, *(uint*)(slot + PressedOffset)),
            (PadButtons)DropOpposites(held, *(uint*)(slot + RepeatOffset)));
    }

    private void Read()
    {
        var input = ReadNow();
        Current = input;
        if (input.Pressed != 0)
        {
            ButtonsPressed?.Invoke(input);
        }
    }

    // As the game does for menus: with up and down both held, down is dropped; with left and right, right.
    private static uint DropOpposites(uint held, uint bits)
    {
        if ((held & 0b1100) == 0b1100)
        {
            bits &= ~(uint)PadButtons.Right;
        }

        if ((held & 0b0011) == 0b0011)
        {
            bits &= ~(uint)PadButtons.Down;
        }

        return bits;
    }
}
