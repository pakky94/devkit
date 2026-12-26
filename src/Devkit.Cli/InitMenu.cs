using System.Text;
using Spectre.Console;

internal static class InitMenu
{
    internal static (ConsoleKey Key, int Row) Prompt(string title, string instructions, IReadOnlyList<string> items,
        int row, ConsoleKey navigationKey, HashSet<string>? selected = null)
    {
        row = Math.Clamp(row, 0, items.Count - 1);
        return AnsiConsole.Live(Render()).AutoClear(true).Start(context =>
        {
            context.Refresh();
            while (true)
            {
                var key = Console.ReadKey(intercept: true).Key;
                if (key == ConsoleKey.Enter || key == navigationKey)
                    return (key, row);

                switch (key)
                {
                    case ConsoleKey.UpArrow:
                        row = (row + items.Count - 1) % items.Count;
                        break;
                    case ConsoleKey.DownArrow:
                        row = (row + 1) % items.Count;
                        break;
                    case ConsoleKey.Spacebar when selected is not null:
                        if (!selected.Remove(items[row]))
                            selected.Add(items[row]);
                        break;
                    default:
                        continue;
                }
                context.UpdateTarget(Render());
                context.Refresh();
            }
        });

        Markup Render()
        {
            var visible = Math.Max(1, AnsiConsole.Profile.Height - 5);
            var first = Math.Max(0, row - visible + 1);
            var text = new StringBuilder(title).AppendLine().AppendLine();
            for (var index = first; index < Math.Min(first + visible, items.Count); index++)
            {
                var item = items[index];
                text.Append(index == row ? "> " : "  ");
                if (selected is not null)
                    text.Append(selected.Contains(item) ? "[[X]] " : "[[ ]] ");
                text.AppendLine(Markup.Escape(item));
            }
            text.AppendLine().Append("[grey]").Append(instructions).Append("[/]");
            return new Markup(text.ToString());
        }
    }
}
