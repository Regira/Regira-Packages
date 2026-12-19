using Regira.Entities.Models;
using Regira.Entities.Keywords.Abstractions;
using Regira.Normalizing;
using Regira.Normalizing.Abstractions;

namespace Regira.Entities.Keywords;

public class QKeywordHelperOptions
{
    /// <summary>
    /// Wildcard character the consumer is using
    /// </summary>
    public string WildcardInput { get; set; } = "*";
    /// <summary>
    /// Wildcard character the data store is using
    /// </summary>
    public string WildcardOutput { get; set; } = "%";
    public bool ApplyNormalize { get; set; } = true;
    /// <summary>
    /// Escapes the keyword's own LIKE wildcards (<c>%</c>, <c>_</c>, <c>[</c>) and <c>\</c> in the patterns
    /// <see cref="QKeywordHelper.ParseKeyword"/> builds, with <see cref="QKeyword.LikeEscape"/>, so a search for
    /// <c>50%</c> or <c>a_b</c> matches those characters as text and only the <see cref="WildcardInput"/> at a keyword's
    /// start or end is a wildcard. On by default; <c>false</c> leaves them in the pattern, where they act as wildcards (and
    /// <c>\</c> escapes the next character).
    /// </summary>
    public bool EscapeLikeWildcards { get; set; } = true;
    /// <summary>
    /// The most keywords one search text may hold (default 32). Each keyword adds a predicate to the query, and EF Core
    /// translates the query recursively, so an unbounded count overflows the stack and ends the process.
    /// <see cref="QKeywordHelper.Parse"/> refuses a longer search with an <see cref="EntityInputException"/>, an HTTP 400.
    /// Zero or below refuses every search; <see cref="int.MaxValue"/> lifts the limit.
    /// </summary>
    public int MaxKeywords { get; set; } = 32;
    /// <summary>
    /// The most characters one search text may hold (default 1,000), counted before it is split into keywords.
    /// <see cref="QKeywordHelper.Parse"/> refuses a longer search with an <see cref="EntityInputException"/>, an HTTP 400.
    /// Zero or below refuses every search; <see cref="int.MaxValue"/> lifts the limit.
    /// </summary>
    public int MaxLength { get; set; } = 1000;
}
public class QKeywordHelper(QKeywordHelperOptions? options = null, INormalizer? normalizer = null) : IQKeywordHelper
{
    QKeywordHelperOptions Options => options ?? new QKeywordHelperOptions();
    private INormalizer Normalizer => Options.ApplyNormalize
        ? normalizer ?? NormalizingDefaults.DefaultPropertyNormalizer ?? new DefaultNormalizer()
        : null!;



    /// <summary>
    /// Splits <paramref name="input"/> on spaces into keywords.
    /// </summary>
    /// <exception cref="EntityInputException">
    /// <paramref name="input"/> is longer than <see cref="QKeywordHelperOptions.MaxLength"/> characters or holds more than
    /// <see cref="QKeywordHelperOptions.MaxKeywords"/> keywords. The error is keyed <c>Q</c>, whichever search field the text
    /// came from, and its args carry <c>max</c>.
    /// </exception>
    public ParsedKeywordCollection Parse(string? input)
    {
        if (input?.Length > Options.MaxLength)
        {
            throw TooLong($"A search text takes at most {Options.MaxLength} characters.", Options.MaxLength);
        }
        var keywords = input?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (keywords.Length > Options.MaxKeywords)
        {
            throw TooLong($"A search text takes at most {Options.MaxKeywords} keywords.", Options.MaxKeywords);
        }
        return new ParsedKeywordCollection(keywords.Select(ParseKeyword), Options.ApplyNormalize ? Normalizer.Normalize(input) : input);
    }

    // the 400 of a refused input, as a search-object list over its limit is refused
    private static EntityInputException<ParsedKeywordCollection> TooLong(string message, int max)
        => new("The search text is not valid.")
        {
            Errors = [new EntityInputError("Q", message, new Dictionary<string, object?> { ["max"] = max })]
        };

    private string? EscapeLike(string? value)
        => Options.EscapeLikeWildcards && value != null
            ? value.Replace(QKeyword.LikeEscape, QKeyword.LikeEscape + QKeyword.LikeEscape)
                .Replace("%", QKeyword.LikeEscape + "%")
                .Replace("_", QKeyword.LikeEscape + "_")
                .Replace("[", QKeyword.LikeEscape + "[")
            : value;

    public QKeyword ParseKeyword(string? input)
    {
        var isStartingWith = input?.StartsWith(Options.WildcardInput) == true;
        var isEndingWith = input?.EndsWith(Options.WildcardInput) == true;
        var trimmed = input?.Trim(Options.WildcardInput.ToCharArray());

        // the patterns take the keyword as text: its own wildcards and the escape character are escaped
        var likeTrimmed = EscapeLike(trimmed);
        var trimmedStartsWith = $"{likeTrimmed}{Options.WildcardOutput}";
        var trimmedEndsWith = $"{Options.WildcardOutput}{likeTrimmed}";
        var trimmedQ = $"{(isStartingWith ? Options.WildcardOutput : "")}{likeTrimmed}{(isEndingWith ? Options.WildcardOutput : "")}";
        var trimmedQW = $"{Options.WildcardOutput}{likeTrimmed}{Options.WildcardOutput}";

        var normalized = Options.ApplyNormalize ? Normalizer.Normalize(trimmed) : trimmed;
        var likeNormalized = EscapeLike(normalized);
        var startsWith = $"{likeNormalized}{Options.WildcardOutput}";
        var endsWith = $"{Options.WildcardOutput}{likeNormalized}";
        var q = $"{(isStartingWith ? Options.WildcardOutput : "")}{likeNormalized}{(isEndingWith ? Options.WildcardOutput : "")}";
        var qw = $"{Options.WildcardOutput}{likeNormalized}{Options.WildcardOutput}";
        return new QKeyword
        {
            Keyword = input,
            HasWildcardAtStart = isStartingWith,
            HasWildcardAtEnd = isEndingWith,
            Trimmed = trimmed,
            TrimmedStartsWith = trimmedStartsWith,
            TrimmedEndsWith = trimmedEndsWith,
            TrimmedQ = trimmedQ,
            TrimmedQW = trimmedQW,
            Normalized = normalized,
            StartsWith = startsWith,
            EndsWith = endsWith,
            Q = q,
            QW = qw
        };
    }
}