namespace FluentSensors.Controls.SensorBar
{
    // one info panel fact drawn as a bar (a volume of a drive, the battery health); fixed values, a SensorBarControl
    // with IsCard off shows it
    public record FactBar(
        string Title,
        string ValueText,
        double Value,
        double Maximum,
        string ReferenceText = "",
        string SensorType = null // the LHM sensor type it would have, for the type color
    );
}
