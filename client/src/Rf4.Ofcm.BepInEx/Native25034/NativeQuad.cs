using UnityEngine;
using WheelsSystem;
using RF4.Client.FishingScene;
using Native = Il2CppSystem.Collections.Generic;
namespace Rf4.Ofcm.BepInEx;

// Original, forward-Z content. The player's own wheel solver drives a
// separate assembly of rigid bodies, pivots and suspension arms.
internal static class NativeQuad
{
    private static GameObject Node(Transform parent, string name, Vector3 p)
    {
        var child = new GameObject(name);
        child.transform.SetParent(parent, false);
        child.transform.localPosition = p;
        return child;
    }

    internal static float Radius(Transform root,bool front)
    {
        var hub=root.Find(front?"FrontTyre":"RearTyre");
        var foot=root.Find(front?"FrontRadius":"RearRadius");
        return hub && foot ? Mathf.Clamp(hub.localPosition.y-foot.localPosition.y,.16f,.56f) : .33f;
    }

    internal static void Balance(Rigidbody body,float steer,float speed)
    {
        // A small inward bank follows the turn. Stabilize roll only so
        // slopes, suspension compression and steering remain native.
        var forward=body.rotation*Vector3.forward;
        float roll=Mathf.Atan2((body.rotation*Vector3.right).y,(body.rotation*Vector3.up).y);
        float target=-steer*Mathf.Clamp01(Mathf.Abs(speed)/5f)*.105f;
        float velocity=Vector3.Dot(body.angularVelocity,forward);
        body.AddTorque(forward*Mathf.Clamp((target-roll)*58f-velocity*9f,-20f,20f),(ForceMode)5);
    }

    private static Rigidbody Mass(GameObject obj, float mass)
    {
        var body = obj.AddComponent<Rigidbody>();
        body.mass = mass;
        return body;
    }

    private static HingeJoint Hinge(Rigidbody body, Rigidbody attached, Vector3 axis, float limit, float torque = 0, float damper = 0)
    {
        var joint = body.gameObject.AddComponent<HingeJoint>();
        joint.axis = axis;
        joint.connectedBody = attached;
        if (limit>0)
        {
            joint.limits = new JointLimits { min=-limit, max=limit };
            joint.useLimits = true;
            joint.spring = new JointSpring { spring=torque, damper=damper, targetPosition=0 };
            joint.useSpring = true;
        }
        return joint;
    }

    private static Mesh Tyre()
    {
        // Unit diameter, axle along X. A convex hull avoids the thin edges of
        // visual treads catching on paving stones.
        const int steps = 24;
        var points = new Vector3[steps*2];
        var faces = new int[steps*6];
        for (var i=0;i<steps;i++)
        {
            float a = i*2*Mathf.PI/steps;
            for (int j=0;j<2;j++)
                points[2*i+j] = new Vector3(j-.5f, Mathf.Sin(a)*.5f, Mathf.Cos(a)*.5f);
            int k=i*2, n=(k+2)%points.Length;
            new[]{k,k+1,n,n,k+1,n+1}.CopyTo(faces,i*6);
        }
        var mesh = new Mesh { name="ATV tyre hull", vertices=points, triangles=faces };
        mesh.RecalculateBounds();
        return mesh;
    }

    internal static QuadBike Attach(GameObject obj, List<UnityEngine.Object> owned)
    {
        var root = obj.transform;
        var motorcycle = root.Find("FrontTyre") != null;
        var frame = Mass(obj,248);
        var center = Node(root,"Mass",new Vector3(0,motorcycle ? -.267f : -.218f,0)).transform;
        var chassis = obj.AddComponent<BoxCollider>();
        chassis.size = new Vector3(motorcycle ? .48f : .85f,.54f,1.83f);
        chassis.center = new Vector3(0,.13f,0);
        var bike = obj.AddComponent<QuadBike>();
        var input=obj.AddComponent<VehicleInput>();
        input.enabled=false;
        var driver=obj.GetComponent<VehicleUserController>();
        driver.vehicle=bike;
        driver.vehicleInput=input;
        // The original limits were copied from a small four-wheeler. Keep
        // its defaults for other maps. Use the same limit in the wheel solver.
        float maximum=motorcycle ? 16.5f : 10.4f;
        float power=motorcycle ? 28f : 16f;
        driver.normalVelocityMPS=motorcycle ? 14.5f : 8f;
        driver.forceVelocityMPS=maximum;
        driver.turnK=.38f;
        driver.isMain=true;
        bike.body = frame;
        bike.centerOfMass = center;
        bike.parameters = new Vehicle.Parameters(maximum,motorcycle ? 5.65f : 4.15f,power,248);
        bike.oldParameters = bike.parameters;
        // Isolate the native steering solver from the visible fork. Native
        // Steering writes its own Transform in LateUpdate on some client builds.
        var barRoot=root.Find("Bars");
        var steeringNode=motorcycle ? Node(root,"PhysicsBars",barRoot.localPosition) : barRoot.gameObject;
        var bars = steeringNode.AddComponent<Steering>();
        bike.steering = bars;
        bars.parameters = bike.steeringParameter = new Steering.Parameters(steeringNode.name,3100,130,116,26,5);
        bike.wheels = new Native.List<Wheel>();
        bike.wheelsParameters = new Native.List<Wheel.Parameters>();
        bike.angularAbsorbers = new Native.List<AngularAbsorber>();
        bike.angularAbsorbersParameters = new Native.List<AngularAbsorber.Parameters>();
        // Interop exposes the two parameter structs as boxed wrappers
        // (string / PhysicMaterial fields). List<T>.Add treats the wrapper
        // as a reference and copies its object header into the native array.
        // Let native IList unbox it or the next Unity asset sweep can crash.
        var suspension = bike.angularAbsorbersParameters.Cast<Il2CppSystem.Collections.IList>();
        var tyres = bike.wheelsParameters.Cast<Il2CppSystem.Collections.IList>();
        var rubber = new PhysicMaterial() { staticFriction=1.3f,dynamicFriction=1.16f,bounciness=0 };
        owned.Add(rubber);
        var hull = Tyre();
        owned.Add(hull);
        var group = Node(root,"Physics",Vector3.zero).transform;

        for (var i=0;i<4;i++)
        {
            var art = root.Find("Wheel"+i);
            var axis = art.localPosition;
            var mount = new Vector3(Mathf.Sign(axis.x)*.112f,axis.y,axis.z);
            var arm = Node(root,"Suspension"+i,mount);
            var pivot = Node(arm.transform,"Pivot"+i,axis-mount);
            art.SetParent(pivot.transform,true);
            var damper = arm.AddComponent<AngularAbsorber>();
            damper.parameters = new AngularAbsorber.Parameters(arm.name,5100,308,16,8);
            damper.oldParameters = damper.parameters;
            damper.body = Mass(Node(group,arm.name+" axle",mount),8);
            damper.connectedBody=frame;
            damper.joint=Hinge(damper.body,frame,Vector3.forward,16,5100,308);
            bike.angularAbsorbers.Add(damper);
            suspension.Add(damper.parameters);

            var w = art.gameObject.AddComponent<Wheel>();
            w.parameters = new Wheel.Parameters(art.name,true,true,13,0,0,rubber);
            w.oldParameters = w.parameters;
            w.body = Mass(Node(group,art.name+" axle",axis),13);
            float diameter=2*Radius(root,i<2);
            w.body.transform.localScale = motorcycle ? new Vector3(.12f,diameter,diameter) : new Vector3(.237f,.676f,.676f);
            w.bodyCollider = w.body.gameObject.AddComponent<MeshCollider>();
            w.bodyCollider.convex = true;
            w.bodyCollider.sharedMesh = hull;
            w.bodyCollider.sharedMaterial = rubber;
            w.wheelMesh = hull;
            w.connectedBody = damper.body;
            w.absorber = arm.transform;
            if (i<2)
            {
                w.turnBody=Mass(Node(group,"Upright"+i,axis),5);
                w.turnJoint=Hinge(w.turnBody,damper.body,Vector3.up,26,3100,116);
                w.steering=bars;
                w.steeringOldParameters=bars.parameters;
            }
            w.joint=Hinge(w.body,i<2?w.turnBody:damper.body,Vector3.right,0);
            w.joint.useMotor=true;
            w.maxVelocityMPS=maximum;
            w.horsepower=power/4;
            bike.wheels.Add(w);
            tyres.Add(w.parameters);
        }
        // The avatar gets its native stance and camera limit from a place,
        // even for land vehicles. This rig has no rental station behaviour.
        // "Seat" is the saddle surface. Native place is the feet/root
        // origin, at road level, even when the rider is sitting.
        var saddle = root.Find("Seat").localPosition;
        var seat = Node(root,"place",new Vector3(saddle.x,-.575f,saddle.z)).AddComponent<BoatPlaceController>();
        seat.boatPose=(jmabnfadkdi)2;
        seat.cameraLimitKey="atv";
        seat.allowBoatControl=true;
        seat.enabled=false;
        if (motorcycle)
        {
            // The level16 ATV uses the steering node as the palm parent.
            // Match its hand axes, then place the palm targets at the actual
            // rubber grips measured in this bike's articulated mesh.
            seat.leftPalm=Node(barRoot,"GripL",new Vector3(-.375f,.143f,-.292f));
            seat.rightPalm=Node(barRoot,"GripR",new Vector3(.375f,.143f,-.292f));
            seat.leftPalm.transform.localRotation=new Quaternion(.35833f,-.60121f,.59291f,.39824f).normalized;
            seat.rightPalm.transform.localRotation=new Quaternion(-.39984f,.57220f,.63804f,.32501f).normalized;
        }
        var holder=obj.AddComponent<QuadController>();
        holder.enabled=false;
        holder.boatPlaces=new BoatPlaceController[]{seat};
        holder.cicmhgacljm=root;
        holder.gifldikgfjc=root;
        holder.molnpfpfikc=input;
        holder.mddblaknlcd=bike;
        holder.jlcdohlkpna=frame;
        return bike;
    }
}
