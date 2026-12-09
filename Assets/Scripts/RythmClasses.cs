using System;
using System.Collections.Generic;

[Serializable]
public class RhythmChart
{
    public string source;
    public string difficulty;
    public float tempo;
    public float duration;
    public List<RhythmEvent> events;
    public List<RhythmEvent> eventsPerTime;

    public List<RhythmSection> sections;
}

[Serializable]
public class RhythmEvent
{
    public float time;
    public string type;
    public float intensity;
    public float travelTime;
    public bool rotateOnApproach;
    public float spawnRotationDegrees;
}

[Serializable]
public class RhythmSection
{
    public float start;
    public float end;
    public string type;
    public float energy;
}
