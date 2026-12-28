using FluentSensors.Controls.SensorGraph;


namespace FluentSensors.Controls.SensorBar
{
    // one part of a CompositionBarControl (in use, modified, standby, free); a filled part has the area fill of a graph,
    // the others only the line that closes them off, and a part without a line is the empty rest of the track
    public record CompositionSegment(
        string Label,
        SensorGraphViewModel ViewModel,
        bool IsFilled,
        bool HasLine = true
    );
}
