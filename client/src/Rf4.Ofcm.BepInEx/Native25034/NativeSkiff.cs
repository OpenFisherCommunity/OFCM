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
    internal static void Stabilize(Rigidbody body, bool brake, float rudder)
    {
        // 25034 interop encodes the named enum constants as null.
        const ForceMode acceleration = (ForceMode)5;
        var rotation = body.rotation;
        var bow = rotation * Vector3.forward;
        var side = Vector3.Cross(Vector3.up, bow).normalized;
        var planarForward = Vector3.Cross(side,Vector3.up);
        var slip = Vector3.Dot(body.velocity, side);
        body.AddForce(-side * Mathf.Clamp(2.8f * slip, -5.4f, 5.4f), acceleration);
        // Water resistance acts in the horizontal plane only. Unlike full
        // reverse, it falls to zero as the boat stops and preserves heave.
        if (brake)
        {
            var along=Vector3.Dot(body.velocity,planarForward);
            body.AddForce(-planarForward * Mathf.Clamp(4f*along,-5.8f,5.8f),acceleration);
        }
        float yaw=Vector3.Dot(body.angularVelocity,Vector3.up);
        body.AddTorque(-Vector3.up*(yaw*(brake?3.5f:1.85f-1.4f*Mathf.Abs(rudder))),acceleration);

        // Measure heel about the keel, independent of heading. Preserve wave
        // motion near level, with stronger righting outside the normal bank.
        var heel = Mathf.Atan2((rotation * Vector3.right).y, (rotation * Vector3.up).y);
        var rate = Vector3.Dot(body.angularVelocity, bow);
        const float bank = 8f * Mathf.Deg2Rad;
        var excess = heel - Mathf.Clamp(heel, -bank, bank);
        var torque = -38f * heel - 95f * excess - 6.5f * rate;
        body.AddTorque(bow * torque, acceleration);
    }

    // A hollow metal socket shares its mesh between the two sides. The
    // origin is its mouth and +Z is the direction of the inserted rod.
    private static Mesh Sleeve()
    {
        const int sides=20;
        var v=new Vector3[4*sides];
        var f=new int[4*sides*6];
        for(int i=0;i<sides;i++)
        {
            float a=2*Mathf.PI*i/sides;
            var axis=new Vector3(Mathf.Cos(a),Mathf.Sin(a),0);
            v[i*4]=axis*.045f-Vector3.forward*.28f;
            v[i*4+1]=axis*.045f;
            v[i*4+2]=axis*.032f;
            v[i*4+3]=axis*.032f-Vector3.forward*.28f;
            for(int j=0;j<4;j++)
            {
                int l=4*i+j,r=4*((i+1)%sides)+j;
                int c=4*i+(j+1)%4,h=4*((i+1)%sides)+(j+1)%4;
                new[]{l,r,h,l,h,c}.CopyTo(f,(i*4+j)*6);
            }
        }
        var mesh=new Mesh{name="Boat rod holder",vertices=v,triangles=f};
        mesh.RecalculateNormals();mesh.RecalculateBounds();
        return mesh;
    }

    private static void AddRests(Transform root,BoatController helm,List<UnityEngine.Object> owned)
    {
        // The steel sleeve is cosmetic. Stripped shaders must not remove the sockets.
        var shader=Shader.Find("Standard");
        Mesh? sleeve=null;
        Material? mat=null;
        if (shader)
        {
            sleeve=Sleeve();
            owned.Add(sleeve);
            mat=new Material(shader){name="Boat socket steel"};
            owned.Add(mat);
            mat.SetColor("_Color",new Color(.31f,.35f,.38f,1f));
            mat.SetFloat("_Metallic",.77f);mat.SetFloat("_Glossiness",.56f);
        }
        var rests=new RodRestController[2];
        for(int i=0;i<2;i++)
        {
            float side=i==0?1:-1;
            var socket=Node(root,"rod_rest_"+(i+1),new Vector3(side*.962f,.786f,-1.43f));
            socket.transform.localRotation=Quaternion.LookRotation(new Vector3(side*.75f,.425f,-.5f),Vector3.up);
            if (sleeve != null && mat != null)
            {
                socket.AddComponent<MeshFilter>().sharedMesh=sleeve;
                socket.AddComponent<MeshRenderer>().sharedMaterial=mat;
            }
            var rest=socket.AddComponent<BoatRodRest>();
            rest.eaacbfpjnjb=helm.Cast<phmgbolhlai>();
            rest.deleteAfterDisconnect=false;
            rest.externalByteAlarm=true;
            rests[i]=rest;
        }
        helm.hcjcjihfpmc=rests;
    }

    internal static BoatController Attach(GameObject obj,List<UnityEngine.Object> owned)
    {
        obj.layer = 16;
        var root = obj.transform;
        var rb = obj.AddComponent<Rigidbody>();
        // The twin outboard model is 7.2 m overall. Older skiffs retain
        // their original footprint, buoyancy grid and handling.
        bool sport=root.Find("BowDeck") && root.Find("MotorPort") && root.Find("MotorStarboard");
        float mass=sport?785f:340f;
        rb.mass=mass;
        rb.useGravity=false;
        var box=obj.AddComponent<BoxCollider>();
        box.center=sport?new Vector3(0,-.055f,-.55f):new Vector3(0,.14f,-.1f);
        box.size=sport?new Vector3(1.99f,.64f,5.74f):new Vector3(1.63f,.62f,3.85f);
        if (sport)
        {
            // A narrower tip avoids invisible square corners when docking.
            var bow=obj.AddComponent<BoxCollider>();
            bow.center=new Vector3(0,.025f,2.80f);
            bow.size=new Vector3(1.24f,.51f,1.10f);
            var transom=obj.AddComponent<BoxCollider>();
            transom.center=new Vector3(0,.06f,-3.52f);
            transom.size=new Vector3(1.24f,.48f,.39f);
        }
        for (int i=-4;i<=4;i++)
        {
            var beam = i>=3 ? (i==4?.2f:.554f) : .73f;
            if(sport) beam=i==4?.21f:i==3?.59f:i==-4?.58f:.82f;
            for(int j=-1;j<2;j++)
            {
                var at = new Vector3(j*beam,(i>=3?.089f*(i-2):0)+Mathf.Abs(j)*.056f,i*(sport?.785f:.49f));
                var marker=Node(root,"marker_"+(i+4)+"_"+(j+1),at).AddComponent<CapsuleCollider>();
                marker.height=sport?.73f:.57f;
                marker.radius=sport?.265f:.198f;
                marker.isTrigger=true;
            }
        }
        Node(root,"marker-nos",new(0,.12f,sport?3.44f:2.17f));
        Node(root,"marker-korma",new(0,.06f,sport?-3.54f:-2.05f));
        Node(root,"thruster",new(0,0,sport?1.4f:.88f));
        obj.AddComponent<BoatBodyEnvironment>();
        var hull=obj.AddComponent<BoatBody>();
        hull.boatMass=mass;
        hull.boatDensity = 535f;
        hull.boatShapeDragFactor=sport?.054f:.068f;
        hull.boatAngularDragFactor=sport?32:27;
        hull.boatAngularDragFactorUseCurve=false;
        hull.setPosOnAwake=false;
        var saddle=root.Find("Seat").localPosition;
        var seat=Node(root,"fisher_place",new(saddle.x,sport?.176f:.16f,saddle.z)).AddComponent<BoatPlaceController>();
        seat.boatPose=(jmabnfadkdi)4;
        seat.cameraLimitKey="boat";
        seat.allowBoatControl=true;
        seat.enabled=false;
        Node(root,"fisher_place_stand",new(0,sport?.176f:.24f,sport?1.29f:.59f));
        Node(root,"anchor_place",new(0,.08f,sport?3.23f:2.1f));
        var screw=Node(root,"engine_propeller",new(0,sport?-.204f:-.25f,sport?-3.656f:-2.17f));
        var bulb=screw.AddComponent<SphereCollider>();
        bulb.radius=.108f;
        bulb.isTrigger=true;
        screw.AddComponent<BodyEnvironment>();
        var motor=Node(root,"Outboard",new(0,.1f,sport?-3.112f:-2.02f));
        var engine=motor.AddComponent<BoatEngineV2>();
        engine.engineTrack=motor.AddComponent<xmod.XMTrack>();
        engine.engineTrack.enabled=false;
        engine.enabled=false;
        var helm=obj.AddComponent<BoatController>();
        if(sport) AddRests(root,helm,owned);
        helm.allowStandUp=false;
        helm.allowMotor=true;
        helm.boatEngine=engine;
        helm.engineForce=sport?6740:2860;
        helm.engineTrollingForce=sport?640f:250f;
        helm.engineTrollingRotationAngleFactor=1.30f;
        helm.engineTrollingRotationForceFactor=1.75f;
        helm.engineMaxRotation=sport?24:28;
        helm.engineLeftRightTorqueScale=sport?.016f:.019f;
        helm.engineForwardTorqueScale=sport?.16f:.21f;
        return helm;
    }
}
