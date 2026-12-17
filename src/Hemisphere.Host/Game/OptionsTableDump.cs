using System.Text;
using Hemisphere.Plugin.Services;
using Hemisphere.Host.Logging;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Writes the game's Options table (table 0x42: the top Options list and every settings page with its rows) to
/// <c>options_table.txt</c> next to the log, once, as soon as the game has loaded it. Research aid for the Options menu
/// API: it gives the page and row keys plugins will target.
/// </summary>
internal sealed unsafe class OptionsTableDump
{
    private const int OptionsTableId = 0x42;
    private const uint PlainTextFormat = 0x2DD873B8;

    private readonly Framework _framework;
    private readonly string _path;

    public OptionsTableDump(Framework framework, string hemisphereDirectory)
    {
        _framework = framework;
        _path = Path.Combine(hemisphereDirectory, "options_table.txt");
    }

    public void Install()
    {
        if (DataTableManager.Addresses.Instance.Value == 0 || DataTableManager.Addresses.GetTable.Value == 0)
        {
            return;
        }

        _framework.Update += OnUpdate;
    }

    private void OnUpdate(FrameworkUpdate update)
    {
        try
        {
            var manager = DataTableManager.Instance();
            if (manager == null)
            {
                return;
            }

            var table = (OptionsTable*)manager->GetTable(OptionsTableId);
            if (table == null || table->Pages.First == table->Pages.Last)
            {
                return;
            }

            // Text keys only resolve once the language is known; the table loads earlier.
            if (GameText.Find("TEXT_000_UI_MAINMENU_014") == null)
            {
                return;
            }

            _framework.Update -= OnUpdate;
            var text = Describe(table);
            File.WriteAllText(_path, text);
            Logger.Info($"Options table: {table->TopRows.As<OptionsTopRow>().Length} top rows, "
                + $"{table->Pages.As<OptionsPageRow>().Length} pages, written to {_path}.");
        }
        catch (Exception ex)
        {
            _framework.Update -= OnUpdate;
            Logger.Error("Writing the Options table failed.", ex);
        }
    }

    private static string Describe(OptionsTable* table)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Options table (data table 0x42). Hashes in hex; text in the current language.");
        sb.AppendLine();
        sb.AppendLine("== Top list");
        foreach (ref var row in table->TopRows.As<OptionsTopRow>())
        {
            sb.AppendLine($"  {row.Id:X8} {Key(row.TextKey)}  filter {row.Filter:X8}  nav {row.NavBarPreset}  desc {Key(row.DescriptionKey)}");
        }

        foreach (ref var page in table->Pages.As<OptionsPageRow>())
        {
            sb.AppendLine();
            sb.AppendLine($"== Page {page.Id:X8} {Key(page.TitleKey)}  layout {page.Layout:X8}");
            foreach (ref var item in page.Items.As<OptionsItemRow>())
            {
                sb.AppendLine($"  {item.Id:X8} {OptionsItemKind.Name(item.Kind),-12} {Key(item.TextKey)}");
                sb.AppendLine($"           desc {Key(item.DescriptionKey)}  nav {item.NavBarPreset}");
                foreach (ref var value in item.Values.As<OptionsValueRow>())
                {
                    var format = value.Format == PlainTextFormat ? "text" : $"{value.Format:X8}";
                    sb.AppendLine($"           value [{format}] {Key(value.TextKey)}  args {value.Argument}, {value.Argument2}");
                }
            }
        }

        return sb.ToString();
    }

    /// <summary>"KEY (text)", or a marker when the field doesn't look like a string.</summary>
    private static string Key(in StdString value)
    {
        if (value.Length > 512 || value.Capacity < 15 || value.Length > value.Capacity)
        {
            return "<not a string>";
        }

        var key = value.ToString();
        if (key.Length == 0)
        {
            return "\"\"";
        }

        var text = GameText.Find(key);
        return text == null ? key : $"{key} \"{text.ReplaceLineEndings(" ")}\"";
    }
}
