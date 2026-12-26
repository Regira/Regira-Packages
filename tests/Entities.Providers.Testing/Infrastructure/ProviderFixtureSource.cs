using System.Collections;
using NUnit.Framework;
using NUnit.Framework.Internal;

namespace Entities.Providers.Testing.Infrastructure;

/// <summary>
/// Supplies the provider parameter to <c>[TestFixtureSource]</c>. All three providers are always listed
/// so the test runner reports them explicitly; the container-backed ones are skipped (Assert.Ignore) in
/// the fixture's OneTimeSetUp when <c>REGIRA_PROVIDER_TESTS=containers</c> is unset or Docker is unavailable.
/// Only those two carry the <c>Containers</c> category, so a run that filters it out still covers SQLite.
/// </summary>
public class ProviderFixtureSource : IEnumerable
{
    public IEnumerator GetEnumerator()
    {
        yield return new TestFixtureData(DbProvider.Sqlite).SetArgDisplayNames(nameof(DbProvider.Sqlite));
        yield return Container(DbProvider.PostgreSql);
        yield return Container(DbProvider.SqlServer);
    }

    private static TestFixtureData Container(DbProvider provider)
    {
        var data = new TestFixtureData(provider).SetArgDisplayNames(provider.ToString());
        data.Properties.Add(PropertyNames.Category, "Containers");
        return data;
    }
}
