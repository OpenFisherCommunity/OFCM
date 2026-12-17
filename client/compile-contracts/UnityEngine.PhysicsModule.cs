// Compile-time signatures only. Never included in OFCM packages.

namespace UnityEngine
{
    public class BoxCollider : UnityEngine.Collider
    {
        public UnityEngine.Vector3 center { get => throw null; set => throw null; }
        public UnityEngine.Vector3 size { get => throw null; set => throw null; }
    }
    public class CapsuleCollider : UnityEngine.Collider
    {
        public int direction { get => throw null; set => throw null; }
        public float height { get => throw null; set => throw null; }
        public float radius { get => throw null; set => throw null; }
    }
    public class Collider : UnityEngine.Component
    {
        public UnityEngine.Rigidbody attachedRigidbody { get => throw null; }
        public bool enabled { get => throw null; set => throw null; }
        public bool isTrigger { get => throw null; set => throw null; }
        public UnityEngine.PhysicMaterial sharedMaterial { get => throw null; set => throw null; }
    }
    public class ConfigurableJoint : UnityEngine.Joint { }
    public enum ForceMode { }
    public class HingeJoint : UnityEngine.Joint
    {
        public UnityEngine.JointLimits limits { get => throw null; set => throw null; }
        public UnityEngine.JointSpring spring { get => throw null; set => throw null; }
        public bool useLimits { get => throw null; set => throw null; }
        public bool useMotor { get => throw null; set => throw null; }
        public bool useSpring { get => throw null; set => throw null; }
    }
    public class Joint : UnityEngine.Component
    {
        public UnityEngine.Vector3 axis { get => throw null; set => throw null; }
        public UnityEngine.Rigidbody connectedBody { get => throw null; set => throw null; }
    }
    public struct JointLimits
    {
        public float max { get => throw null; set => throw null; }
        public float min { get => throw null; set => throw null; }
    }
    public struct JointSpring
    {
        public float damper;
        public float spring;
        public float targetPosition;
    }
    public class MeshCollider : UnityEngine.Collider
    {
        public bool convex { get => throw null; set => throw null; }
        public UnityEngine.Mesh sharedMesh { get => throw null; set => throw null; }
    }
    public class PhysicMaterial : UnityEngine.Object
    {
        public PhysicMaterial() => throw null;
        public float bounciness { get => throw null; set => throw null; }
        public float dynamicFriction { get => throw null; set => throw null; }
        public float staticFriction { get => throw null; set => throw null; }
    }
    public class Physics : Il2CppSystem.Object
    {
        public static bool CheckCapsule(UnityEngine.Vector3 start, UnityEngine.Vector3 end, float radius, int layerMask, UnityEngine.QueryTriggerInteraction queryTriggerInteraction) => throw null;
        public static bool Raycast(UnityEngine.Vector3 origin, UnityEngine.Vector3 direction, out UnityEngine.RaycastHit hitInfo, float maxDistance, int layerMask, UnityEngine.QueryTriggerInteraction queryTriggerInteraction) => throw null;
        public static void SyncTransforms() => throw null;
    }
    public enum QueryTriggerInteraction { }
    public struct RaycastHit
    {
        public UnityEngine.Collider collider { get => throw null; }
        public UnityEngine.Vector3 normal { get => throw null; set => throw null; }
        public UnityEngine.Vector3 point { get => throw null; set => throw null; }
        public UnityEngine.Transform transform { get => throw null; }
    }
    public class Rigidbody : UnityEngine.Component
    {
        public void AddForce(UnityEngine.Vector3 force, UnityEngine.ForceMode mode) => throw null;
        public void AddTorque(UnityEngine.Vector3 torque, UnityEngine.ForceMode mode) => throw null;
        public void WakeUp() => throw null;
        public UnityEngine.Vector3 angularVelocity { get => throw null; set => throw null; }
        public UnityEngine.Vector3 centerOfMass { get => throw null; set => throw null; }
        public bool isKinematic { get => throw null; set => throw null; }
        public float mass { get => throw null; set => throw null; }
        public UnityEngine.Quaternion rotation { get => throw null; set => throw null; }
        public bool useGravity { get => throw null; set => throw null; }
        public UnityEngine.Vector3 velocity { get => throw null; set => throw null; }
    }
    public class SphereCollider : UnityEngine.Collider
    {
        public float radius { get => throw null; set => throw null; }
    }
}
