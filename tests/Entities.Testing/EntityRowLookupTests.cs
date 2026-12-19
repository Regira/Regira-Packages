using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services;

namespace Entities.Testing;

/// <summary>
/// The answer of a lookup by id: the row asked for, or a failure that says which of two causes it is, without the id of
/// a row the caller did not ask for.
/// </summary>
[TestFixture]
public class EntityRowLookupTests
{
    private sealed class Row<TKey> : IEntity<TKey>
    {
        public TKey Id { get; set; } = default!;
    }

    [Test]
    public void The_Row_Asked_For_Is_Answered()
    {
        var row = new Row<int> { Id = 5 };
        Assert.That(EntityRowLookup.Requested(5, [row]), Is.SameAs(row));
        Assert.That(EntityRowLookup.Requested(5, Array.Empty<Row<int>>()), Is.Null);
    }

    [Test]
    public void Another_Row_Fails_Without_Its_Id()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => EntityRowLookup.Requested(5, [new Row<int> { Id = 6123 }]));
        Assert.That(ex!.Message, Does.Contain("id filter is not applied").And.Contain("'5'").And.Not.Contain("6123"));
    }

    [Test]
    public void Two_Rows_With_The_Id_Asked_For_Fail_As_A_Repeated_Row()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => EntityRowLookup.Requested(5, [new Row<int> { Id = 5 }, new Row<int> { Id = 5 }]));
        Assert.That(ex!.Message, Does.Contain("more than one row with that id").And.Not.Contain("id filter is not applied"));
    }

    // identity resolution answers one instance for a repeated row: it is one row
    [Test]
    public void The_Same_Instance_Twice_Is_One_Row()
    {
        var row = new Row<int> { Id = 5 };
        Assert.That(EntityRowLookup.Requested(5, [row, row]), Is.SameAs(row));
    }

    // a database with a case-insensitive collation answers abc to ABC: that is the row asked for
    [TestCase("abc", "ABC", true)]
    [TestCase("abc ", "Abc", true)]
    [TestCase("abc", "abd", false)]
    [TestCase(" abc", "abc", false)]
    public void A_String_Key_Matches_As_The_Common_Collations_Do(string stored, string requested, bool same)
    {
        Assert.That(EntityRowLookup.SameKey(stored, requested), Is.EqualTo(same));
        var row = new Row<string> { Id = stored };
        if (same)
        {
            Assert.That(EntityRowLookup.Requested(requested, [row]), Is.SameAs(row));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => EntityRowLookup.Requested(requested, [row]));
        }
    }

    [Test]
    public void The_Id_In_The_Message_Carries_No_Line_Break()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => EntityRowLookup.Requested("a\nb", [new Row<string> { Id = "c" }]));
        Assert.That(ex!.Message, Does.Contain("'a?b'").And.Not.Contain("\n"));
    }
}
