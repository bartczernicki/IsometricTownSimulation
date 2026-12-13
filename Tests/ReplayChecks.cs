using System.Security.Cryptography;
using System.Text;
using Americana.Simulation;

public static class ReplayChecks
{
    public static void Allocation()
    {
        var town = new TownSimulation(2046, true);
        town.Configure("people", 300); town.Configure("traffic", 80); town.Configure("time", 14);
        for (var i = 0; i < 400; i++) town.Advance(.05);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) town.Advance(.05);
        Console.WriteLine($"Allocated bytes in 1000 steps: {GC.GetAllocatedBytesForCurrentThread() - before}");
    }

    public static void Run()
    {
        foreach (var seed in new[] { 1946, 2046 })
        {
            var town = new TownSimulation(seed, true);
            town.Configure("people", 300); town.Configure("traffic", 80); town.Configure("time", 14);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (var i = 0; i < 6000; i++)
            {
                var snapshot = town.Advance(.05);
                if (i % 10 == 0) hash.AppendData(Encoding.UTF8.GetBytes(SnapshotJson.Serialize(snapshot)));
                if (i % 1000 == 999) hash.AppendData(Encoding.UTF8.GetBytes(town.ExportMemory()));
            }
            Console.WriteLine($"{seed}: {Convert.ToHexString(hash.GetHashAndReset())}");
        }
    }
}
