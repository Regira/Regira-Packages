namespace Regira.Entities.Attributes;

/// <summary>
/// Declares that a write of the entity also writes what this navigation holds: a new object in it is inserted and an
/// object with a key is tracked as EF tracks it. It opens this one navigation: the navigations of the object it holds
/// are checked as the entity's own are, so a new row below it is refused unless that navigation is declared too.
/// Without it (or a <c>Related()</c> registration for a collection), the <c>IEntityService</c> write path refuses a
/// navigation that would insert a row of another type, and reduces an object that carries the key of an existing row
/// to that key, leaving the row itself unchanged.
/// <para>
/// For an aggregate whose parts have no endpoint of their own (an address that lives only with its customer, a
/// one-to-one detail created with its owner). The nested rows run no prepper or validator of their own, and the
/// owner's endpoint writes them for every caller that may write the owner.
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class WriteNestedAttribute : Attribute;
