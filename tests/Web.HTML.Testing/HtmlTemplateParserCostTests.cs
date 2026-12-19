using System.Collections;
using System.Text;
using Regira.Serializing.Newtonsoft.Json;
using Regira.Web.HTML;

namespace Web.HTML.Testing;

/// <summary>
/// What a render reads of its model, counted rather than timed: every model entry the parser enumerates, against a
/// template with many block names.
/// </summary>
[TestFixture]
public class HtmlTemplateParserCostTests
{
    private const int Rows = 2_000;

    // a 2,000-row list of two fields per row, flattened as the parser flattens a model: lines.0.a, lines.0.b, …
    private static CountingDictionary Model()
    {
        var model = new CountingDictionary();
        for (var i = 0; i < Rows; i++)
        {
            model[$"lines.{i}.a"] = i;
            model[$"lines.{i}.b"] = $"b{i}";
        }
        return model;
    }

    // block names of letters only, as the template syntax takes them: ba, bb, … none of them the model's own
    private static string EmptyBlocks(int count)
    {
        var template = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            var name = "b";
            for (var n = i; n > 0 || name.Length == 1; n /= 26)
            {
                name += (char)('a' + n % 26);
            }
            template.Append($"<!--{{{{{name}}}}}-->\nx\n<!--{{{{/{name}}}}}-->\n");
        }
        return template.ToString();
    }

    [Test]
    public void Distinct_Empty_Block_Names_Read_The_Model_A_Bounded_Number_Of_Times()
    {
        var model = Model();
        var parser = new CountingParser();

        var output = parser.Render(EmptyBlocks(2_000), model);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(output.Trim(), Is.Empty);
            // the model has 4,000 entries: reading it a few times over is the render's own cost, once per block is not
            Assert.That(model.EntriesRead, Is.LessThanOrEqualTo(4 * model.Count), $"{model.EntriesRead:N0} entries read");
        }
    }

    // a block counts one item where it stands, so many empty blocks are bounded too
    [Test]
    public void Each_Block_Counts_Toward_MaxRenderedItems_Even_Without_Rows()
    {
        var parser = new CountingParser { MaxRenderedItems = 1_999 };

        var ex = Assert.Throws<FormatException>(() => parser.Render(EmptyBlocks(2_000), Model()));
        Assert.That(ex!.Message, Does.Contain(nameof(HtmlTemplateParser.MaxRenderedItems)));
        Assert.DoesNotThrow(() => new CountingParser { MaxRenderedItems = 2_000 }.Render(EmptyBlocks(2_000), Model()));
    }

    private sealed class CountingParser() : HtmlTemplateParser(new JsonSerializer())
    {
        public string Render(string template, IDictionary<string, object?> model) => ProcessInput(template, model);
    }

    // a dictionary that counts every entry enumerated from it
    private sealed class CountingDictionary : IDictionary<string, object?>
    {
        private readonly Dictionary<string, object?> _inner = new();
        public long EntriesRead { get; private set; }

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
        {
            foreach (var entry in _inner)
            {
                EntriesRead++;
                yield return entry;
            }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Add(KeyValuePair<string, object?> item) => _inner.Add(item.Key, item.Value);
        public void Clear() => _inner.Clear();
        public bool Contains(KeyValuePair<string, object?> item) => ((ICollection<KeyValuePair<string, object?>>)_inner).Contains(item);
        public void CopyTo(KeyValuePair<string, object?>[] array, int arrayIndex) => ((ICollection<KeyValuePair<string, object?>>)_inner).CopyTo(array, arrayIndex);
        public bool Remove(KeyValuePair<string, object?> item) => _inner.Remove(item.Key);
        public int Count => _inner.Count;
        public bool IsReadOnly => false;
        public void Add(string key, object? value) => _inner.Add(key, value);
        public bool ContainsKey(string key) => _inner.ContainsKey(key);
        public bool Remove(string key) => _inner.Remove(key);
        public bool TryGetValue(string key, out object? value) => _inner.TryGetValue(key, out value);
        public object? this[string key] { get => _inner[key]; set => _inner[key] = value; }
        public ICollection<string> Keys => _inner.Keys;
        public ICollection<object?> Values => _inner.Values;
    }
}
