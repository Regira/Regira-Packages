using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using CsvHelper;

namespace Regira.Office.Csv.CsvHelper.Internal;

/// <summary>
/// Maps a class that has no CsvHelper record mapper by its public properties: one column per property of a type that
/// converts from and to text, named by <see cref="CsvColumnAttribute"/> where present. Properties marked
/// <see cref="CsvIgnoreAttribute"/> are skipped, and <see cref="CsvFormatAttribute"/> sets the format a value is
/// written in and the formats it is read with.
/// </summary>
internal static class ReflectionRecordMapper<T>
{
    private sealed record Column(PropertyInfo Property, Type ValueType, IReadOnlyList<string> Names, bool Optional, IReadOnlyList<string> Formats);

    private static readonly Column[] Columns = typeof(T)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<CsvIgnoreAttribute>() == null)
        .Select(p => (Property: p, ValueType: Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType))
        .Where(x => IsTextConvertible(x.ValueType))
        .Select(x =>
        {
            var column = x.Property.GetCustomAttribute<CsvColumnAttribute>();
            var format = x.Property.GetCustomAttribute<CsvFormatAttribute>();
            var names = new List<string> { column?.Name ?? x.Property.Name };
            names.AddRange(column?.AlternateNames ?? []);
            return new Column(x.Property, x.ValueType, names, column?.Optional ?? false, format?.Formats ?? []);
        })
        .ToArray();

    public static async Task<List<T>> Read(CsvReader csvReader, CultureInfo culture)
    {
        var records = new List<T>();
        (Column Column, int Index)[]? map = null;
        while (await csvReader.ReadAsync())
        {
            map ??= MapHeader(csvReader.Headers);
            var record = Activator.CreateInstance<T>();
            foreach (var (column, index) in map)
            {
                var text = index < csvReader.FieldCount ? csvReader.GetString(index) : string.Empty;
                object? value;
                try
                {
                    value = Parse(text, column, culture);
                }
                catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException or NotSupportedException)
                {
                    throw new CsvFormatException($"'{text}' in column '{column.Names[0]}' is not a valid {column.ValueType.Name} for {typeof(T).Name}.{column.Property.Name}.",
                        csvReader.RowNumber, csvReader.ByteOffset, ex)
                    {
                        Member = column.Property.Name,
                        FieldIndex = index,
                    };
                }
                column.Property.SetValue(record, value);
            }
            records.Add(record);
        }
        // a header without rows is checked too: a missing column is a fault of the file, not of its row count
        if (map == null && csvReader.Headers is { Count: > 0 } headers)
        {
            MapHeader(headers);
        }
        return records;
    }

    public static async Task Write(CsvWriter csvWriter, IEnumerable<T> items, CultureInfo culture)
    {
        var columns = Columns.Where(c => c.Property.GetMethod?.IsPublic == true).ToArray();
        if (columns.Length == 0)
        {
            throw new InvalidOperationException($"{typeof(T).Name} has no public property to write as a column.");
        }

        foreach (var column in columns)
        {
            csvWriter.WriteField(column.Names[0]);
        }
        await csvWriter.EndRecordAsync();

        foreach (var item in items)
        {
            foreach (var column in columns)
            {
                var format = column.Formats.Count > 0 ? column.Formats[0] : null;
                csvWriter.WriteField(CsvValueFormatter.Format(column.Property.GetValue(item), culture, format));
            }
            await csvWriter.EndRecordAsync();
        }
    }

    private static (Column Column, int Index)[] MapHeader(IReadOnlyList<string> headers)
    {
        var map = new List<(Column, int)>();
        var missing = new List<string>();
        foreach (var column in Columns.Where(c => c.Property.SetMethod?.IsPublic == true))
        {
            var index = FindHeader(headers, column.Names);
            if (index >= 0)
            {
                map.Add((column, index));
            }
            else if (!column.Optional)
            {
                missing.Add(column.Names[0]);
            }
        }

        return missing.Count == 0
            ? map.ToArray()
            : throw new KeyNotFoundException($"The header has no column for {typeof(T).Name}: {string.Join(", ", missing.Select(m => $"'{m}'"))}. Mark a property that may be missing [CsvColumn(Optional = true)].");
    }
    private static int FindHeader(IReadOnlyList<string> headers, IReadOnlyList<string> names)
    {
        // Exactly first, then ignoring case and surrounding whitespace, as CsvHelper's generated mappers match
        foreach (var name in names)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                if (headers[i] == name)
                {
                    return i;
                }
            }
        }
        foreach (var name in names)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                if (string.Equals(headers[i].Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static object? Parse(string text, Column column, CultureInfo culture)
    {
        var type = column.ValueType;
        if (type == typeof(string))
        {
            return text;
        }
        if (text.Length == 0 && (!column.Property.PropertyType.IsValueType || Nullable.GetUnderlyingType(column.Property.PropertyType) != null))
        {
            return null;
        }

        var formats = column.Formats.ToArray();
        if (type.IsEnum)
        {
            return Enum.Parse(type, text, true);
        }
        if (type == typeof(bool))
        {
            return text.Trim().ToLowerInvariant() switch
            {
                "true" or "1" or "yes" or "y" => true,
                "false" or "0" or "no" or "n" => false,
                _ => throw new FormatException($"'{text}' is not a boolean."),
            };
        }
        if (type == typeof(Guid))
        {
            return Guid.Parse(text);
        }
        if (type == typeof(DateTime))
        {
            return formats.Length > 0 ? DateTime.ParseExact(text, formats, culture, DateTimeStyles.None) : DateTime.Parse(text, culture);
        }
        if (type == typeof(DateTimeOffset))
        {
            return formats.Length > 0 ? DateTimeOffset.ParseExact(text, formats, culture, DateTimeStyles.None) : DateTimeOffset.Parse(text, culture);
        }
        if (type == typeof(DateOnly))
        {
            return formats.Length > 0 ? DateOnly.ParseExact(text, formats, culture) : DateOnly.Parse(text, culture);
        }
        if (type == typeof(TimeOnly))
        {
            return formats.Length > 0 ? TimeOnly.ParseExact(text, formats, culture) : TimeOnly.Parse(text, culture);
        }
        if (type == typeof(TimeSpan))
        {
            return formats.Length > 0 ? TimeSpan.ParseExact(text, formats, culture) : TimeSpan.Parse(text, culture);
        }
        if (typeof(IConvertible).IsAssignableFrom(type))
        {
            return Convert.ChangeType(text, type, culture);
        }
        return TypeDescriptor.GetConverter(type).ConvertFromString(null, culture, text);
    }

    private static bool IsTextConvertible(Type type)
        => type == typeof(string)
           || type.IsPrimitive
           || type.IsEnum
           || type == typeof(decimal)
           || type == typeof(DateTime)
           || type == typeof(DateTimeOffset)
           || type == typeof(DateOnly)
           || type == typeof(TimeOnly)
           || type == typeof(TimeSpan)
           || type == typeof(Guid)
           || type == typeof(Uri);
}
