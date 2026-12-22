using System.Security.Cryptography;
using System.Text;
using IsometricTownSimulation;
using IsometricTownSimulation.Snapshots;

public static class ReplayChecks
{
    // Keep the same 300 resident identities in every world. Only the active
    // population changes, exposing work that scales with inactive residents.
    private static readonly (int People, int Cars)[] Densities = [(300, 80), (240, 60), (120, 30), (0, 0)];

    private static TownSimulation CreateTown(int seed, int people, int cars)
    {
        var town = new TownSimulation(seed, true);
        town.Configure("people", people);
        town.Configure("traffic", cars);
        town.Configure("time", 14);
        return town;
    }

    public static void Allocation()
    {
        foreach (var (people, cars) in Densities)
        {
            var town = CreateTown(2046, people, cars);
            for (var i = 0; i < 400; i++) town.Advance(.05);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) town.Advance(.05);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Console.WriteLine($"{people}/{cars} allocated bytes in 1000 steps: {bytes}");
        }
    }

    public static void Run()
    {
        foreach (var seed in new[] { 1946, 2046 })
        foreach (var (people, cars) in Densities)
        {
            var town = CreateTown(seed, people, cars);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (var i = 0; i < 6000; i++)
            {
                var snapshot = town.Advance(.05);
                if (i % 10 == 0) hash.AppendData(Encoding.UTF8.GetBytes(SnapshotJson.Serialize(snapshot)));
                if (i % 1000 == 999) hash.AppendData(Encoding.UTF8.GetBytes(town.ExportMemory()));
            }
            Console.WriteLine($"{seed} {people}/{cars}: {Convert.ToHexString(hash.GetHashAndReset())}");
        }
    }
}
