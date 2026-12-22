namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    // Apartment banks face the avenue beside the door. Keep the letter slot
    // and the carrier's stance aligned on both sides of the street.
    public sealed record MailBank(string Home, double X, double Z, int Facing);
}
