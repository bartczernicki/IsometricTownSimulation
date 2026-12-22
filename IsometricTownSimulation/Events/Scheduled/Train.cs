using static IsometricTownSimulation.Transportation.Rail.TrainSchedule;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Runs the train on a two-minute cycle of elapsed simulation time. The train
/// reaches the platform after 42 seconds, stops for 23 seconds for passengers
/// and mail, then departs. Changing the town clock leaves the train in motion.
/// </summary>
internal static class Train
{
    private const int Cycle = 120, Arrival = 42, Departure = 65;

    internal static bool AtPlatform(double elapsed) => Sample(elapsed).State == Phase.AtPlatform;

    internal static string Title(bool nightMail) =>
        nightMail ? "The night mail from Chicago" : "The Chicago train brings mail and returning families";

    // The next arrival is strictly after the sample, even on the arrival tick.
    internal static double NextArrival(double elapsed)
    {
        var arrival = Math.Floor(elapsed / Cycle) * Cycle + Arrival;
        return arrival > elapsed ? arrival : arrival + Cycle;
    }

    internal static double CurrentDeparture(double elapsed) => Math.Floor(elapsed / Cycle) * Cycle + Departure;

    internal static double StopProgress(double elapsed) =>
        Math.Clamp((elapsed % Cycle - Arrival) / (Departure - Arrival), 0, 1);

    internal static Pose Sample(double elapsed)
    {
        var cycle = elapsed % Cycle;
        var arrival = Math.Min(1, cycle / Arrival);
        var departure = Math.Max(0, (cycle - Departure) / (Cycle - Departure));
        var x = cycle < Arrival ? -80 + 66 * (2 * arrival - arrival * arrival) :
            cycle < Departure ? -14 : -14 + 154 * departure * departure;
        var velocity = cycle < Arrival ? 132 / Arrival * (1 - arrival) :
            cycle < Departure ? 0 : 308 / (Cycle - Departure) * departure;
        var phase = cycle < Arrival ? Phase.Arriving : cycle < Departure ? Phase.AtPlatform : Phase.Departing;
        return new(x, velocity, x < 88, phase);
    }
}
