using System.Dynamic;
using System.Globalization;
using CsvHelper;
using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.Office.Csv.Abstractions;
using Regira.Office.Csv.CsvHelper.Internal;
using Regira.Office.Csv.Models;
using Regira.Office.MimeTypes;
using Regira.Utilities;

namespace Regira.Office.Csv.CsvHelper;

/// <summary>Reads and writes rows as dictionaries: one entry per column, the header text as its key.</summary>
public class CsvManager(CsvHelperOptions? options = null) : CsvManager<IDictionary<string, object>>(options), ICsvService;
/// <summary>
/// Reads and writes rows of <typeparamref name="T"/>. A type with a CsvHelper record mapper (<c>[CsvRecord] partial</c>
/// in a project that references CsvHelper itself, so its source generator runs) is mapped by that generated code;
/// any other class with a parameterless constructor is mapped by its public properties, honouring CsvHelper's
/// <c>[CsvColumn]</c> names and <c>Optional</c>, <c>[CsvIgnore]</c> and <c>[CsvFormat]</c>. A dictionary type reads each
/// row as a <c>Dictionary&lt;string, object&gt;</c> of strings, and <c>object</c> (or <c>dynamic</c>) as an
/// <see cref="ExpandoObject"/>.
/// </summary>
public class CsvManager<T>(CsvHelperOptions? defaultOptions = null) : ICsvService<T>
{
    // CsvHelper's source generator registers a reader and a writer for each [CsvRecord] or [CsvRecordMap] type
    private static bool HasGeneratedMapper => CsvRecordWriter.IsRegistered<T>();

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
        await using var csvReader = GetReader(tr, options);

        if (HasGeneratedMapper)
        {
            var records = new List<T>();
            await foreach (var record in csvReader.GetRecordsAsync<T>())
            {
                records.Add(record);
            }
            return records;
        }

        if (typeof(T) == typeof(object))
        {
            var rows = await ReadDictionaries(csvReader);
            return rows.Select(row => (T)(object)ToExpando(row)).ToList();
        }
        if (typeof(T).IsAssignableFrom(typeof(Dictionary<string, object>)))
        {
            var rows = await ReadDictionaries(csvReader);
            return rows.Cast<T>().ToList();
        }

        return await ReflectionRecordMapper<T>.Read(csvReader, GetCulture(options));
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
        await sw.FlushAsync(cancellationToken);

        ms.Seek(0, SeekOrigin.Begin);
        return ms.ToMemoryFile(ContentTypes.CSV);
    }
    protected internal virtual async Task Write(TextWriter tw, IEnumerable<T> items, CsvOptions? options = null)
    {
        await using var csvWriter = GetWriter(tw, options);

        if (HasGeneratedMapper)
        {
            await csvWriter.WriteRecordsAsync(items);
            return;
        }

        if (typeof(T) == typeof(object) || typeof(IDictionary<string, object>).IsAssignableFrom(typeof(T)))
        {
            var rows = items.Select(item => item as IDictionary<string, object> ?? DictionaryUtility.ToDictionary(item)!);
            await WriteDictionaries(csvWriter, rows, options);
            return;
        }

        await ReflectionRecordMapper<T>.Write(csvWriter, items, GetCulture(options));
    }

    /// <summary>Opens a reader on <paramref name="tr"/>, which it leaves open.</summary>
    protected CsvReader GetReader(TextReader tr, CsvOptions? options) => CsvReader.Create(tr, GetReaderOptions(options), true);
    /// <summary>Opens a writer on <paramref name="tw"/>, which it flushes on dispose and leaves open.</summary>
    protected CsvWriter GetWriter(TextWriter tw, CsvOptions? options) => CsvWriter.Create(tw, GetWriterOptions(options), true);
    /// <summary>
    /// The per-call <paramref name="options"/> set <see cref="CsvOptions.Delimiter"/> and <see cref="CsvOptions.Culture"/>;
    /// <see cref="CsvHelperOptions.IgnoreBadData"/> and <see cref="CsvHelperOptions.PreserveWhitespace"/> come from the
    /// options this manager was created with.
    /// </summary>
    protected CsvReaderOptions GetReaderOptions(CsvOptions? options)
    {
        var defaults = GetDefaultOptions();
        return new CsvReaderOptions
        {
            Separator = GetSeparator(options),
            FormatProvider = GetCulture(options),
            TrimWhitespace = !defaults.PreserveWhitespace,
            MalformedData = defaults.IgnoreBadData ? CsvMalformedDataHandling.Recover : CsvMalformedDataHandling.Throw,
        };
    }
    /// <inheritdoc cref="GetReaderOptions"/>
    protected CsvWriterOptions GetWriterOptions(CsvOptions? options)
        => new()
        {
            Separator = GetSeparator(options),
            FormatProvider = GetCulture(options),
            Quoting = CsvQuoting.WhenNeededOrWhitespace,
        };

    private static async Task<List<IDictionary<string, object>>> ReadDictionaries(CsvReader csvReader)
    {
        var items = new List<IDictionary<string, object>>();
        IReadOnlyList<string>? keys = null;
        while (await csvReader.ReadAsync())
        {
            keys ??= csvReader.Headers;
            IDictionary<string, object> dic = new Dictionary<string, object>();
            var count = Math.Min(keys.Count, csvReader.FieldCount);
            for (var i = 0; i < count; i++)
            {
                dic[keys[i]] = csvReader.GetString(i);
            }
            items.Add(dic);
        }
        return items;
    }
    private async Task WriteDictionaries(CsvWriter csvWriter, IEnumerable<IDictionary<string, object>> items, CsvOptions? options)
    {
        var culture = GetCulture(options);
        var itemList = items.AsList();
        var keys = itemList.SelectMany(x => x.Keys).Distinct().ToArray();
        if (keys.Length == 0)
        {
            return;
        }

        foreach (var key in keys)
        {
            csvWriter.WriteField(key);
        }
        await csvWriter.EndRecordAsync();
        foreach (var item in itemList)
        {
            foreach (var key in keys)
            {
                csvWriter.WriteField(item.TryGetValue(key, out var value) ? CsvValueFormatter.Format(value, culture, null) : string.Empty);
            }
            await csvWriter.EndRecordAsync();
        }
    }

    private static ExpandoObject ToExpando(IDictionary<string, object> row)
    {
        var expando = new ExpandoObject();
        var target = (IDictionary<string, object?>)expando;
        foreach (var (key, value) in row)
        {
            target[key] = value;
        }
        return expando;
    }

    private CsvHelperOptions GetDefaultOptions() => _defaultOptions ??= new CsvHelperOptions();
    private CultureInfo GetCulture(CsvOptions? options) => options?.Culture ?? GetDefaultOptions().Culture;
    private char GetSeparator(CsvOptions? options)
    {
        var delimiter = options?.Delimiter ?? GetDefaultOptions().Delimiter;
        return delimiter.Length == 1
            ? delimiter[0]
            : throw new NotSupportedException($"CsvHelper reads and writes a delimiter of one character, not '{delimiter}'.");
    }
}
