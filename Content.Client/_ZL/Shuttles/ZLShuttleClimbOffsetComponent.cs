// Z-level improvements by Monolith and erisws (eris-pzn2), adapted via CarpFinder for SpaceStation-Zlevels.

using System.Numerics;

namespace Content.Client.ZL.Shuttles;

/// <summary>One frame's sprite translation during a timed shuttle climb.</summary>
[RegisterComponent]
public sealed partial class ZLShuttleClimbOffsetComponent : Component
{
    public Vector2 BaseOffset;
    public Vector2 WrittenOffset;
    public Vector2 WorldPush;
    public bool Applied;
}
