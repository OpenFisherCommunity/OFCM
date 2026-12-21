namespace Rf4.Ofcm.BepInEx;

// Keep this independent of Unity so the exact time response can be tested
// without an active game client. Inputs are signed intentions in [-1,1].
internal struct WaterDriveInput
{
    internal float Steering { get; private set; }
    internal float Throttle { get; private set; }
    internal bool Braking { get; private set; }

    // Index order is stable when neither socket is occupied. Never return
    // an occupied slot, even when the other side is missing or unavailable.
    internal static int Socket(bool firstFree, bool secondFree) =>
        firstFree ? 0 : secondFree ? 1 : -1;

    // Native spin rigs write cached rod guides in reverse before the free
    // line. Extra support points (e.g. bite alarms) precede their guide.
    internal static int GuidePoint(int guide, int count, int points, int extraA, int extraB)
    {
        if(guide<0 || guide>=count || count<2 || count>64)return -1;
        if(points==count)return count-1-guide;
        bool a=extraA>=0 && extraA<count, b=extraB>=0 && extraB<count;
        if(points!=count+(a?1:0)+(b?1:0))return -1;
        return points-1-guide-(a && extraA<=guide?1:0)-(b && extraB<=guide?1:0);
    }

    internal static bool ToggleTrolling(bool enabled,bool boat,bool parked) =>
        boat && !parked && !enabled;

    // Losing keyboard ownership removes manual input, not the J governor.
    // Never continue a manual ride or an unready session on background input.
    internal static bool NeedsBrake(bool ready, bool focus, bool trolling, bool brake) =>
        !ready || (focus ? brake : !trolling);

    // A neutral stick still commands forward motion while trolling. Include
    // that direction in the boundary check even when the hull is stationary.
    internal static float TravelIntent(bool trolling, float throttle) =>
        trolling && throttle == 0 ? 1f : throttle;

    // Neutral sticks hold approximately 4 km/h. Forward can raise it to
    // 6 km/h. Negative input and the brake override this governor.
    internal static float TrollingDemand(float along,float requested) =>
        requested<0 ? 0f : Math.Clamp(.055f+(1.11f+.55f*requested-along)*.36f,0f,.31f);

    private static float Toward(float value, float target, float delta) =>
        value + Math.Clamp(target - value, -delta, delta);

    internal void Advance(bool boat, float along, float turn, float throttle, bool brake, float dt)
    {
        // Reversing at speed is a brake request until the drive train has
        // slowed down. A held brake may never feed reverse thrust.
        Braking=brake || throttle*along < -.42f;
        float speed=Math.Abs(along);
        float lockLimit=1f/(1f+speed*speed*(boat?.006f:.019f));
        float steerRate=turn==0 ? (boat?4.6f:6.5f) : (boat?2.8f:3.9f);
        Steering=Toward(Steering,turn*lockLimit,steerRate*dt);
        if (Braking)
        {
            Throttle=0;
            return;
        }
        float demand=throttle<0 ? throttle*(boat?.47f:.61f) : throttle;
        float slew=demand==0 ? 5f : (boat?1.65f:2.6f);
        Throttle=Toward(Throttle,demand,slew*dt);
    }
}
