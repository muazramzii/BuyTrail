using System.Globalization;
using System.Reflection;
using System.Text;

namespace ProcureFlow.Application.Reporting;

public static class Csv
{
    public static byte[] Write<T>(IEnumerable<T> rows)
    {
        var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType != typeof(Guid)).ToArray();
        var text = new StringBuilder();
        text.AppendLine(string.Join(',', properties.Select(p => p.Name)));
        foreach (var row in rows) text.AppendLine(string.Join(',', properties.Select(p => Field(p.GetValue(row)))));
        // The byte order mark lets Excel open UTF-8 names correctly.
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    private static string Field(object? value)
    {
        if (value is null) return "";
        if (value is not string) return value is DateTimeOffset at ? at.ToString("o", CultureInfo.InvariantCulture) : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        var text = (string)value;
        // A leading formula character would run as a formula when opened in a spreadsheet.
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
        return text.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }
}
