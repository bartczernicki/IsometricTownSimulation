namespace Americana.Simulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    private void CreateNeighborhood()
    {
        void Site(string id, string name, string activity, int capacity, double duration, double opens,
            double closes, bool indoor, string effects, NeedDelta needs)
        {
            var site = TownLayout.CompactSites.Single(s => s.Id == id);
            AddPublic(id, name, activity, site.X, site.Z, capacity, duration, opens, closes, indoor, effects, needs);
        }

        Site("school", "Maplewood Elementary School", "read", 24, 32, 8, 16, true,
            "summer reading and lessons", new(Stimulation: -.6));
        Site("market", "Parker’s Fresh Market", "eat", 12, 16, 6, 21, true,
            "purchase a packed lunch and eat", new(Hunger: -.65));
        Site("library", "Carnegie Reading Room", "read", 12, 28, 8, 20, true,
            "borrow a book", new(Stimulation: -.55));
        Site("cooperative", "Sunrise Farmers’ Cooperative", "eat", 8, 14, 6, 19, true,
            "buy fruit and a fresh sandwich", new(Hunger: -.6));
        Site("hall", "Veterans’ Community Hall", "socialize", 12, 26, 8, 23, true,
            "neighbors and returning servicemen", new(Social: -.5));
        Site("memorial", "Victory Rose Garden", "explore", 12, 20, 0, 24, false,
            "quiet reflection among the roses", new(Stimulation: -.35, Comfort: -.3));
        for (var row = 0; row < 3; row++)
            for (var side = 0; side < 2; side++)
            {
                var id = 3 + row * 2 + side;
                Site($"home-{id}", $"{(side == 0 ? "Maple" : "Elm")} Court · {row + 1}", "shelter", 40, 18, 0, 24, true,
                    "a private apartment and porch shelter", new(Safety: -.5));
            }
    }

    private static ResidentAppearance ComposeAppearance(int seed, int id, string role)
    {
        var rng = new SeededRandom(SeededRandom.Derive(seed, id + 500_000));
        var child = role is "newsboy" or "hopscotch" or "chase" || id > 12 && id % 11 == 0;
        var female = id == 4 || id % 2 == 1;
        return new(child ? "child" : female ? "woman" : "man", rng.Between(child ? .62 : .91, child ? .82 : 1.13),
            rng.Between(.79, 1.27), (int)(rng.Next() * 4), (int)(rng.Next() * 4),
            (int)(rng.Next() * 3), (int)(rng.Next() * 4), (int)(rng.Next() * 5));
    }

    private bool TryVisibleFood(Mind mind, AgentObservation observation)
    {
        if (!expanded || observation.Inside || observation.VehicleId is not null || mind.Needs.Hunger < .68 ||
            mind.Goal?.Activity == "eat" || mind.Stage == "Perform" || mind.Goal?.Activity == "assist") return false;
        var shop = publicAffordances.Where(a => a.Indoor && a.Activity == "eat" && Eligible(mind, a) &&
            Distance(observation.X, observation.Z, a.X, a.Z) <= 18).MinBy(a => Distance(observation.X, observation.Z, a.X, a.Z));
        if (shop is null) return false;
        mind.Discovered.Add(shop.Id);
        if (mind.Goal is not null) Interrupt(mind, "A hungry neighbor has noticed an open food store.", true);
        return StartGoal(mind, shop, $"Hungry ({mind.Needs.Hunger:P0}) and sees open {shop.Name}; walk there, purchase and eat.");
    }

    private string Carrying(Mind m)
    {
        if (m.CarryUntil > now) return m.CarriedItem;
        return m.Identity.Role switch
        {
            "newsboy" => "newspaper", "postal" => "mailbag",
            _ when m.Intent.Gesture == "watering" => "watering-can",
            _ when m.Intent.Gesture == "repairing" && m.HasTools => "toolbox",
            _ when m.Identity.Occupation == "Student" => "schoolbook",
            _ => ""
        };
    }
}
