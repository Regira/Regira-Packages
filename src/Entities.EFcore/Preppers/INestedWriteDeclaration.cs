namespace Regira.Entities.EFcore.Preppers;

/// <summary>
/// Implemented by a prepper that writes one navigation of its entity itself, such as the <c>Related()</c> sync and the
/// attachment preppers. The write service then lets that navigation through: without a declaration, a write that would
/// insert a row of another entity type through a navigation is refused (see <c>EntityWriteService.GuardNestedWrites</c>).
/// A custom prepper that syncs a collection the client sends implements it too.
/// <para>
/// A declaration opens that one navigation: the objects it holds are written with the entity, and their own
/// navigations are checked as the entity's are, with <see cref="ItemDeclarations"/>. A prepper registered for a base
/// type or an interface (a global <c>AddPrepper&lt;T&gt;()</c>) opens the navigation of that name on every entity it
/// matches.
/// </para>
/// </summary>
public interface INestedWriteDeclaration
{
    /// <summary>The navigation, by its property name.</summary>
    string NavigationName { get; }
    /// <summary>
    /// The declarations for the navigations of each object the navigation holds (a nested <c>Related()</c>). Empty: none
    /// of them is written with it, and an object below it without a key is refused.
    /// </summary>
    IEnumerable<INestedWriteDeclaration> ItemDeclarations { get; }
}

/// <summary>A declaration that is not itself a prepper.</summary>
public sealed record NestedWriteDeclaration(string NavigationName, IEnumerable<INestedWriteDeclaration>? ItemDeclarations = null)
    : INestedWriteDeclaration
{
    /// <inheritdoc />
    public IEnumerable<INestedWriteDeclaration> ItemDeclarations { get; init; } = ItemDeclarations ?? [];
}

internal static class NestedWriteDeclarations
{
    /// <summary>The property a navigation selector reads, such as <c>Lines</c> for <c>x =&gt; x.Lines</c>.</summary>
    public static string NameOf(System.Linq.Expressions.LambdaExpression selector)
    {
        var body = selector.Body;
        while (body is System.Linq.Expressions.UnaryExpression unary)
        {
            body = unary.Operand;
        }
        return body is System.Linq.Expressions.MemberExpression member
            ? member.Member.Name
            : throw new ArgumentException($"Expected a property selector such as x => x.Lines, got {selector}.", nameof(selector));
    }
}
