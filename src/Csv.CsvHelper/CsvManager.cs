using CsvHelper;
using CsvHelper.Configuration;
using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.Office.Csv.Abstractions;
using Regira.Office.Csv.Models;
using Regira.Office.MimeTypes;
using Regira.Utilities;
using System.Globalization;

namespace Regira.Office.Csv.CsvHelper;

public class CsvManager(CsvHelperOptions? options = null) : CsvManager<IDictionary<string, object>>(options), ICsvService
{
    protected internal override async Task<List<IDictionary<string, object>>> Read(TextReader tr, CsvOptions? options = null)
    {
        using var csvReader = GetReader(tr, options);

        // headers
        var keys = new List<string>();
        await csvReader.ReadAsync();
        // GetField, not TryGetField: that one answers false on bad data too, and the reader then stays on that row
        for (var i = 0; i < csvReader.Parser.Count; i++)
        {
            keys.Add(csvReader.GetField(i)!);
        }

        var items = new List<IDictionary<string, object>>();

        while (await csvReader.ReadAsync())
        {
            var dic = new Dictionary<string, object>();
            // a short row has no key for the cells it lacks
            var count = Math.Min(keys.Count, csvReader.Parser.Count);
            for (var i = 0; i < count; i++)
            {
                dic[keys[i]] = csvReader.GetField(i)!;
            }
            items.Add(dic);
        }

        return items;
    }
    protected internal override async Task Write(TextWriter tw, IEnumerable<IDictionary<string, object>> items, CsvOptions? options = null)
    {
        await using var csvWriter = GetWriter(tw, options);

        var itemList = items.AsList();
        var keys = itemList.SelectMany(x => x.Keys).Distinct().ToArray();

        foreach (var key in keys)
        {
            csvWriter.WriteField(key);
        }
        foreach (var item in itemList)
        {
            await csvWriter.NextRecordAsync();
            foreach (var key in keys)
            {
                csvWriter.WriteField(item.TryGetValue(key, out var value) ? value : string.Empty);
            }
        }
    }
}
/// <summary>Leaves a cell that reads as a number (<c>-5</c>) as it is when formulas are escaped.</summary>
internal sealed class FormulaSafeWriter(TextWriter writer, CsvConfiguration configuration) : CsvWriter(writer, configuration, true)
{
    private readonly CultureInfo _culture = configuration.CultureInfo;
    // set while a converted field of a type whose text cannot carry the caller's is written: a number, a bool, a date or
    // time, a Guid or an enum carries no formula, and an escape would keep the manager from reading its own export back;
    // every other type, a struct holding text (a strongly-typed id) among them, is escaped like text
    private bool _notText;
    private static readonly HashSet<Type> NotText =
    [
        typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
        typeof(Int128), typeof(UInt128), typeof(nint), typeof(nuint), typeof(float), typeof(double), typeof(Half), typeof(decimal),
        typeof(bool), typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan), typeof(Guid),
    ];

    public override void WriteConvertedField(string? field, Type fieldType)
    {
        var type = Nullable.GetUnderlyingType(fieldType) ?? fieldType;
        _notText = type.IsEnum || NotText.Contains(type);
        try
        {
            base.WriteConvertedField(field, fieldType);
        }
        finally
        {
            _notText = false;
        }
    }

    protected override string SanitizeForInjection(string field)
        => _notText || double.TryParse(field, NumberStyles.Float | NumberStyles.AllowThousands, _culture, out _)
            ? field
            : base.SanitizeForInjection(field);
}
public class CsvManager<T>(CsvHelperOptions? defaultOptions = null) : ICsvService<T>
{
    private CsvHelperOptions? _defaultOptions = defaultOptions;

    public async Task<List<T>> Read(string input, CsvOptions? options = null, CancellationToken cancellationToken = default)
    {
        using var sr = new StringReader(input);
        return await Read(sr, options);
    }
    public async Task<List<T>> Read(IBinaryFile input, CsvOptions? options = null, CancellationToken cancellationToken = default)
    {
        using var ms = input.GetStream() ?? throw new Exception("Could not get contents of file");
        using var sr = new StreamReader(ms);
        return await Read(sr, options);
    }
    protected internal virtual async Task<List<T>> Read(TextReader tr, CsvOptions? options = null)
    {
        using var csvReader = GetReader(tr, options);

        var records = csvReader.GetRecordsAsync<T>();
        return await records.ToListAsync();
    }


    public async Task<string> Write(IEnumerable<T> items, CsvOptions? options = null, CancellationToken cancellationToken = default)
    {
        await using var sw = new StringWriter();
        await Write(sw, items, options);
        return sw.ToString();
    }
    public async Task<IMemoryFile> WriteFile(IEnumerable<T> items, CsvOptions? options = null, CancellationToken cancellationToken = default)
    {
        // create a MemoryStream to avoid error "Cannot access a closed Stream"
        var ms = new MemoryStream();
        var sw = new StreamWriter(ms);

        await Write(sw, items, options);

        ms.Seek(0, SeekOrigin.Begin);
        return ms.ToMemoryFile(ContentTypes.CSV);
    }
    protected internal virtual async Task Write(TextWriter tw, IEnumerable<T> items, CsvOptions? options = null)
    {
        await using var csvWriter = GetWriter(tw, options);
        await csvWriter.WriteRecordsAsync(items);
    }

    protected CsvReader GetReader(TextReader tr, CsvOptions? options) => new(tr, GetConfiguration(options), true);
    protected CsvWriter GetWriter(TextWriter tw, CsvOptions? options) => new FormulaSafeWriter(tw, GetConfiguration(options));
    protected CsvConfiguration GetConfiguration(CsvOptions? options)
    {
        _defaultOptions ??= new CsvHelperOptions();
        var config = new CsvConfiguration(options?.Culture ?? _defaultOptions.Culture)
        {
            TrimOptions = _defaultOptions.PreserveWhitespace ? TrimOptions.None : TrimOptions.Trim,
            Delimiter = options?.Delimiter ?? _defaultOptions.Delimiter,
        };

        if (_defaultOptions.IgnoreBadData)
        {
            config.BadDataFound = null;
        }
        if (_defaultOptions.EscapeFormulas)
        {
            // '=', '+', '-', '@', tab and CR, as CsvHelper lists them
            config.InjectionOptions = InjectionOptions.Escape;
        }

        return config;
    }
}