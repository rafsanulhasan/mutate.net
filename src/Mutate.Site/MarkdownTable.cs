using Markdig.Extensions.Tables;
using Markdig.Syntax;

namespace MutateNet.Site;

/// <summary>A table of a Markdown file, read by the names of its columns, so that the site shows the numbers of the docs and not copies of them.</summary>
internal sealed class MarkdownTable
{
    private readonly string _file;
    private readonly string[] _columns;
    private readonly string[][] _rows;

    private MarkdownTable(string file, Table table)
    {
        _file = file;
        string[][] rows = [.. table.OfType<TableRow>().Select(r => r.Select(c => MarkdownPage.Text(c)).ToArray())];
        _columns = rows[0];
        _rows = rows[1..];
    }

    /// <summary>The rows of all tables of <paramref name="file"/> that have all of <paramref name="columns"/>.</summary>
    public static Row[] Rows(string root, string file, params string[] columns)
    {
        Row[] rows = [.. Markdig.Markdown.Parse(File.ReadAllText(Path.Combine(root, file)), MarkdownFile.Pipeline).Descendants<Table>()
            .Select(t => new MarkdownTable(file, t))
            .Where(t => columns.All(t._columns.Contains))
            .SelectMany(t => t._rows.Select(cells => new Row(t, cells)))];
        return rows.Length > 0 ? rows : throw new SiteException($"{file} has no table with the columns {string.Join(", ", columns)}");
    }

    internal readonly struct Row(MarkdownTable table, string[] cells)
    {
        /// <summary>False for the default value, which a search that finds nothing returns.</summary>
        public bool Exists => cells is not null;

        public string this[string column] => cells[Array.IndexOf(table._columns, column)];

        /// <summary>A time such as <c>17 min 38 s</c>, <c>4 min 39 s (3 runs)</c> or <c>0.7 s</c>, in seconds.</summary>
        public double Seconds(string column) => Duration.TryParse(this[column], out double seconds)
            ? seconds
            : throw new SiteException($"{table._file}: \"{this[column]}\" in the column {column} is no time");
    }
}
