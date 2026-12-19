namespace Regira.Security.Authentication.Jwt.Services;

/// <summary>
/// The audiences a bearer scheme accepts, one rule for every scheme: the non-blank entries of an <c>Audiences</c> list,
/// or else a non-blank <c>Audience</c>. An empty list, or one holding only blank entries, names no audience, so it
/// neither replaces a set <c>Audience</c> nor stands for "accept any audience". Binding an empty JSON array leaves the
/// property <c>null</c>, so an empty list comes from code; a blank-only list comes from configuration too
/// (<c>[""]</c>, or an <c>Audiences:0</c> key fed from an empty variable). <c>null</c> and an empty list resolve the same here.
/// </summary>
internal static class JwtAudiences
{
    public static string[] Resolve(IEnumerable<string?>? audiences, string? audience)
    {
        var listed = audiences?
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .Distinct(StringComparer.Ordinal)
            .ToArray() ?? [];
        if (listed.Length > 0)
        {
            return listed;
        }
        return string.IsNullOrWhiteSpace(audience) ? [] : [audience];
    }

    /// <summary>
    /// An <c>Audiences</c> list that has entries, all of them blank, beside a blank <c>Audience</c>: a host that meant to
    /// name an audience and got an empty value. <c>null</c> and an empty list are not blank-only.
    /// </summary>
    public static bool IsBlankOnly(IEnumerable<string?>? audiences, string? audience)
        => audiences != null && audiences.Any() && audiences.All(string.IsNullOrWhiteSpace) && string.IsNullOrWhiteSpace(audience);
}
