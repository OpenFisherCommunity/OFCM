namespace Rf4.Ofcm.BepInEx;

// Pure synthesis and mix response, independent of Unity and the sound device.
internal static class WaterMotorSound
{
    internal const int Rate=24000;
    internal const int Samples=Rate*2;

    internal static float[] Loop(bool boat,bool wash)
    {
        // Seeded, band-limited motor harmonics. Twin outboards run at slightly
        // different rates. The motorcycle has a tighter four-stroke pulse.
        var rng=new Random(boat?7509:4397);
        const int seam=Rate/16;
        var data=new float[Samples+seam];
        double rumble=0, hiss=0, spray=0;
        for(int i=0;i<data.Length;i++)
        {
            double t=(double)i/Rate, w=2*Math.PI*t;
            double white=rng.NextDouble()*2-1;
            rumble+=.073*(white-rumble);
            hiss+=.51*(white-hiss);
            spray+=.19*(white-spray);
            double y;
            if(wash)
            {
                double surge=boat? .73+.22*Math.Sin(1.5*w)+.11*Math.Sin(3*w+.23)
                                 : .75+.062*Math.Sin(11*w)+.034*Math.Sin(47*w);
                y=boat?(rumble*.89+(hiss-spray)*.41)*surge
                      :(rumble*.54+(spray-rumble)*.65+(hiss-spray)*.164)*surge;
            }
            else
            {
                double phase=(boat?44:37)*w+.055*Math.Sin(3*w)+.034*Math.Sin(4.5*w);
                double twin=boat?phase+.5*w:phase+.57;
                double pressure=.53+.38*Math.Cos(phase*2.0)+.07*Math.Cos(phase);
                y=.22*Math.Sin(phase)+.19*Math.Sin(2*phase+.14)+
                  .084*Math.Sin(4*phase+.7)+.033*Math.Sin(7*phase);
                y+=boat?.13*Math.Sin(twin*2)+.045*Math.Sin(twin*3)
                       :.085*Math.Sin(3*phase+.3)+.048*Math.Sin(6*phase+.13);
                y+=pressure*(rumble*.45+(spray-rumble)*.13);
            }
            data[i]=(float)Math.Clamp(y,-.87,.87);
        }
        // Continue through the wrap so a looping AudioClip never hard-cuts
        // broadband tyre and wave noise. No allocation in the driving loop.
        for(int i=0;i<seam;i++){
            float a=(float)i/seam;
            a=a*a*(3-2*a);
            data[i]=data[Samples+i]*(1-a)+data[i]*a;
        }
        Array.Resize(ref data,Samples);
        return data;
    }

    internal readonly record struct Mix(float Engine,float Pitch,float Wash,float WashPitch);
    internal static Mix Levels(bool boat,float speed,float throttle,bool braking)
    {
        float motion=Math.Clamp(Math.Abs(speed)/(boat?14f:10.4f),0,1);
        float load=braking?0:Math.Clamp(Math.Abs(throttle),0,1);
        float rev=Math.Clamp(.57f*motion+.53f*load,0,1);
        return new Mix((boat?.15f:.13f)+.118f*rev+.044f*load,
            (boat?.77f:.82f)+rev*(boat?1.12f:1.48f),
            motion*(boat?.30f:.21f)+(!boat && braking?.067f*motion:0),
            .77f+motion*(boat?.51f:.79f));
    }
    internal static float Rotation(float previous,float metres,float radius) =>
        (previous+metres/(Math.Clamp(radius,.10f,1f)*(MathF.PI/180)))%360f;
}
