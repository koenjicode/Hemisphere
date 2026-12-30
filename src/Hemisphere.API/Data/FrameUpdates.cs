using Hemisphere.Plugin.Services;

namespace Hemisphere.Data;

/// <summary>Arguments of <see cref="IBattle.PreBattleFrame"/> and <see cref="IBattle.PostBattleFrame"/>.</summary>
/// <param name="Flag">First argument of the game's battle frame function. Meaning not mapped yet.</param>
/// <param name="StepTime">Second argument (a float the game stores in the training module). Meaning not mapped yet.</param>
public readonly record struct BattleFrameUpdate(bool Flag, float StepTime);

/// <summary>Arguments of <see cref="IFramework.Update"/>.</summary>
/// <param name="FrameCount">Engine frames since Hemisphere started.</param>
/// <param name="DeltaTime">Wall-clock time since the previous engine frame.</param>
public readonly record struct FrameworkUpdate(ulong FrameCount, TimeSpan DeltaTime);
