using MongoDB.Driver;
using Regira.DAL.MongoDB.Core;
using Regira.Serializing.Newtonsoft.Json;

namespace DAL.MongoDB.Testing;

/// <summary>
/// A call that names one row by its id and gets no id: it is refused, and touches no row. Without an id the filter
/// would be empty, and an empty filter matches the first row of the collection, or every row.
/// </summary>
[TestFixture]
[Category("MongoDb")]
public class RepositoryIdTests
{
    private MongoSettings _settings = null!;
    private PersonRepository _repo = null!;

    [SetUp]
    public async Task SetUp()
    {
        _settings = new MongoSettings("localhost", $"Test-{Guid.NewGuid()}");
        _repo = new PersonRepository(new MongoCommunicator(_settings), new JsonSerializer());
        await _repo.Save(new Person { Title = "first" });
        await _repo.Save(new Person { Title = "second" });
    }

    [TearDown]
    public async Task TearDown()
    {
        await new MongoClient(_settings.ToMongoClientSettings()).DropDatabaseAsync(_settings.DatabaseName);
    }

    [TestCase(null)]
    [TestCase("")]
    public async Task Delete_Without_An_Id_Is_Refused_And_Deletes_Nothing(string? id)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _repo.Delete(new Person { Id = id }));

        Assert.That(await _repo.Count(), Is.EqualTo(2));
    }

    [TestCase(null)]
    [TestCase("")]
    public async Task Details_Without_An_Id_Is_Refused(string? id)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _repo.Details(id!));
    }

    // with one row in the collection, an empty filter would return that row as the answer
    [Test]
    public async Task Details_Without_An_Id_Does_Not_Return_The_Only_Row()
    {
        await _repo.Delete((await _repo.List()).First());

        await Assert.ThrowsAsync<ArgumentException>(() => _repo.Details(null!));
    }

    [TestCase("")]
    public async Task Save_With_An_Empty_Id_Is_Refused_And_Changes_Nothing(string id)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _repo.Save(new Person { Id = id, Title = "replaced" }));

        Assert.That((await _repo.List()).Select(x => x.Title), Is.EquivalentTo(new[] { "first", "second" }));
    }

    [Test]
    public async Task Save_Without_An_Id_Inserts()
    {
        await _repo.Save(new Person { Title = "third" });

        Assert.That(await _repo.Count(), Is.EqualTo(3));
    }

    [Test]
    public async Task Delete_With_An_Id_Deletes_That_Row_Only()
    {
        var second = (await _repo.List()).Single(x => x.Title == "second");

        Assert.That(await _repo.Delete(second), Is.EqualTo(1));
        Assert.That((await _repo.List()).Select(x => x.Title), Is.EqualTo(new[] { "first" }));
    }
}
