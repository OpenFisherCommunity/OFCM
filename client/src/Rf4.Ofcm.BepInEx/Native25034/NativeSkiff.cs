using RF4.Client.BodyPhysics;
using RF4.Client.FishingScene;
using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

internal static class NativeSkiff
{
    private static GameObject Node(Transform root, string key, Vector3 xyz)
    {
        var child = new GameObject(key);
        child.layer = root.gameObject.layer;
        child.transform.SetParent(root, false);
        child.transform.localPosition = xyz;
        return child;
    }
    // The stock engine applies thrust at the stern. A short, light hull
    // also needs lateral keel resistance and a restoring roll moment.
    // Run once per physics tick on the occupied, pack-owned boat only.
    internal static void Stabilize(Rigidbody body)
    {
        // 25034 interop encodes the named enum constants as null.
        const ForceMode acceleration = (ForceMode)5;
        var rotation = body.rotation;
        var bow = rotation * Vector3.forward;
        var side = Vector3.Cross(Vector3.up, bow).normalized;
        var slip = Vector3.Dot(body.velocity, side);
        body.AddForce(-side * Mathf.Clamp(2f * slip, -4f, 4f), acceleration);

        // Measure heel about the keel, independent of heading. Preserve wave
        // motion near level, with stronger righting outside the normal bank.
        var heel = Mathf.Atan2((rotation * Vector3.right).y, (rotation * Vector3.up).y);
        var rate = Vector3.Dot(body.angularVelocity, bow);
        const float bank = 8f * Mathf.Deg2Rad;
        var excess = heel - Mathf.Clamp(heel, -bank, bank);
        var torque = -38f * heel - 95f * excess - 6.5f * rate;
        body.AddTorque(bow * torque, acceleration);
    }

    internal static BoatController Attach(GameObject obj)
    {
        obj.layer = 16;
        var root = obj.transform;
        var rb = obj.AddComponent<Rigidbody>();
        rb.mass=340;
        rb.useGravity=false;
        var box=obj.AddComponent<BoxCollider>();
        box.center=new Vector3(0,.14f,-.1f);
        box.size=new Vector3(1.63f,.62f,3.85f);
        for (int i=-4;i<=4;i++)
        {
            var beam = i>=3 ? (i==4?.2f:.554f) : .73f;
            for(int j=-1;j<2;j++)
            {
                var at = new Vector3(j*beam,(i>=3?.089f*(i-2):0)+Mathf.Abs(j)*.056f,i*.49f);
                var marker=Node(root,"marker_"+(i+4)+"_"+(j+1),at).AddComponent<CapsuleCollider>();
                marker.height=.57f;
                marker.radius=.198f;
                marker.isTrigger=true;
            }
        }
        Node(root,"marker-nos",new(0,.12f,2.17f));
        Node(root,"marker-korma",new(0,.06f,-2.05f));
        Node(root,"thruster",new(0,0,.88f));
        obj.AddComponent<BoatBodyEnvironment>();
        var hull=obj.AddComponent<BoatBody>();
        hull.boatMass=340;
        hull.boatDensity = 535f;
        hull.boatShapeDragFactor=.068f;
        hull.boatAngularDragFactor=27;
        hull.boatAngularDragFactorUseCurve=false;
        hull.setPosOnAwake=false;
        Node(root,"fisher_place",root.Find("Seat").localPosition);
        Node(root,"fisher_place_stand",new(0,.24f,.59f));
        Node(root,"anchor_place",new(0,.08f,2.1f));
        var screw=Node(root,"engine_propeller",new(0,-.25f,-2.17f));
        var bulb=screw.AddComponent<SphereCollider>();
        bulb.radius=.108f;
        bulb.isTrigger=true;
        screw.AddComponent<BodyEnvironment>();
        var motor=Node(root,"Outboard",new(0,.1f,-2.02f));
        var engine=motor.AddComponent<BoatEngineV2>();
        engine.engineTrack=motor.AddComponent<xmod.XMTrack>();
        engine.engineTrack.enabled=false;
        engine.enabled=false;
        var helm=obj.AddComponent<BoatController>();
        helm.allowStandUp=true;
        helm.allowMotor=true;
        helm.boatEngine=engine;
        helm.engineForce=3130;
        helm.engineMaxRotation=28;
        helm.engineLeftRightTorqueScale=.023f;
        helm.engineForwardTorqueScale=.21f;
        return helm;
    }
}
