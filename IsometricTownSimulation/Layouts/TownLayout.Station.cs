namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    // Local coordinates are shared by the joiner placing each stool in the
    // scene and the pedestrian controller walking its occupant through the room.
    public sealed record Station(string Task, double X, double Z, double Yaw);
}
