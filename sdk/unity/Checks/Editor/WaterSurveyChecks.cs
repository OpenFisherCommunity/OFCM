using System;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ofcm.Authoring
{
    // Run only in a fresh editor project in batch mode.
    public static class WaterSurveyChecks
    {
        static void CheckTiles(int w, int h, bool linear)
        {
            var array = new Texture2DArray(w, h, 2, TextureFormat.BC7, true, linear);
            try
            {
                array.wrapModeU = TextureWrapMode.Repeat;
                array.wrapModeV = TextureWrapMode.Clamp;
                var pixels = new Color32[w * h];
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color32(42, (byte)(i % 255), 73, 255);
                WaterTextures.WriteSlice(array, 0, pixels);
                Array.Clear(pixels, 0, pixels.Length);
                WaterTextures.WriteSlice(array, 1, pixels);
                array.Apply(false, false);
                for (int mip = 0; mip < array.mipmapCount; mip++)
                {
                    var a = array.GetPixelData<byte>(mip, 0);
                    var b = array.GetPixelData<byte>(mip, 1);
                    for (int i = 0; i < a.Length; i += 16)
                    {
                        bool different = false;
                        for (int j = 0; j < 16; j++) different |= a[i + j] != b[i + j];
                        if (!different || a[i] == 0 || b[i] == 0)
                            throw new Exception($"BC7 edge or slice lost at {w}×{h} mip {mip} block {i / 16}");
                    }
                }
                try { WaterTextures.WriteSlice(array, 0, new Color32[w * h - 1]); }
                catch (ArgumentException) { return; }
                throw new Exception("Short tile accepted");
            }
            finally { Object.DestroyImmediate(array); }
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode required");
            CheckTiles(76, 76, false);
            CheckTiles(64, 64, true);
            CheckTiles(76, 40, true);
            Debug.Log("WATER_BC7_OK sizes=3 slices=6 rejects=3");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Wharf").transform;
            var counter = new GameObject("repair").transform;
            counter.SetParent(root);
            counter.position = new Vector3(-2, .16f, 0);
            counter.rotation = Quaternion.Euler(0, 90, 0);
            const string data = @"{
                ""waterRuntime"": { ""dryRects"":[{""x"":0,""z"":0,""sx"":8,""sz"":4}] },
                ""pointsOfInterest"":[{""id"":""repair"",""position"":[-2,0.16,0],""kind"":""workshop""}]}";

            BoxCollider Solid(float x, float y, float span, float height, float depth)
            {
                var collider = new GameObject("plank").AddComponent<BoxCollider>();
                collider.transform.SetParent(root);
                collider.transform.position = new Vector3(x, y, 0);
                collider.size = new Vector3(span, height, depth);
                return collider;
            }

            void Survey() => WaterSurvey.Check(root, data, 0, new Vector3(3, .16f, 0));
            void Expect(string message)
            {
                try { Survey(); }
                catch (InvalidOperationException ex) when (ex.Message.Contains(message)) { return; }
                throw new Exception("Survey accepted invalid dock: " + message);
            }
            Solid(2.25f, -.1f, 3.5f, .2f, 4);
            Solid(-2.25f, -.1f, 3.5f, .2f, 4);
            var bridge = Solid(0, -.1f, 1.03f, .2f, 4);
            Survey();
            bridge.transform.SetParent(null);
            Expect("no approach");
            bridge.transform.SetParent(root);
            var box = Solid(-.75f, .25f, .24f, .5f, .36f);
            Expect("obstructed");
            box.isTrigger = true;
            Survey();
            var awning = Solid(-1.65f, 1.28f, .08f, .21f, 1.25f);
            Expect("obstructed");
            Object.DestroyImmediate(awning.gameObject);
            counter.position += Vector3.forward * .5f;
            Expect("misplaced");
            counter.position -= Vector3.forward * .5f;
            Survey();
            var craft = new GameObject("Skiff").transform;
            craft.SetParent(root);
            craft.position = new Vector3(30, 0, 0);
            void NoExit(string hazard)
            {
                Physics.SyncTransforms();
                if (Water.WaterLanding.TryExit(root, craft, true, out var invalid))
                    throw new Exception($"Selected {hazard} at {invalid}");
            }
            var pillar = Solid(31.44f, .275f, .18f, .55f, .18f);
            NoExit("bollard");
            pillar.size = new Vector3(.56f, .55f, .8f);
            NoExit("thin edge");
            pillar.size = new Vector3(.84f, .55f, .85f);
            var roof = Solid(31.44f, 2.23f, .9f, .15f, .85f);
            NoExit("low canopy");
            Object.DestroyImmediate(roof.gameObject);
            pillar.transform.SetParent(null);
            NoExit("other scene");
            pillar.transform.SetParent(root);
            Physics.SyncTransforms();
            if (!Water.WaterLanding.TryExit(root, craft, true, out var p) ||
                !Water.WaterLanding.InReach(craft, true, p) || Mathf.Abs(p.y - .64f) > .001f)
                throw new Exception("No valid berth");
            pillar.transform.position += Vector3.right * 1.5f;
            Physics.SyncTransforms();
            if (!Water.WaterLanding.TryExit(root, craft, true, out _) ||
                Water.WaterLanding.TryExit(root, craft, false, out _))
                throw new Exception("Reboarding radius ignored");
            Object.DestroyImmediate(pillar.gameObject);
            var marker = new GameObject("BowDeck").transform;
            marker.SetParent(craft, false);
            marker.localPosition = new Vector3(0, .345f, 1.29f);
            craft.position -= Vector3.up * .2f;
            craft.rotation = Quaternion.Euler(4, 32, -2);
            var course = Quaternion.Euler(0, 32, 0);
            var walk = Solid(0, 0, 4, .2f, 1.5f);
            walk.transform.rotation = course;
            Vector3 At(float x, float y, float z) =>
                new Vector3(30, 0, 0) + course * new Vector3(x, y, z);
            void Aim(Vector3 direction, bool expected, string scenario)
            {
                Physics.SyncTransforms();
                bool found = Water.WaterLanding.TryExit(root, craft, true, marker.position,
                    course * direction, out var at);
                if (found != expected || (found &&
                    (!Water.WaterLanding.InReach(craft, true, at) || Mathf.Abs(at.y - 1.25f) > .005f)))
                    throw new Exception($"Deck exit {scenario}: found={found} at={at}");
            }
            walk.transform.position = At(0, 1.06f, 4.42f);
            Aim(Vector3.forward, true, "bow");
            Aim(-Vector3.forward, false, "quay behind observer");
            var railing = Solid(0, 0, 5, 1.12f, .08f);
            railing.transform.rotation = course;
            railing.transform.position = At(0, 1.72f, 3.69f);
            Aim(Vector3.forward, false, "railing across bow");
            railing.size = new Vector3(5, .22f, .08f);
            railing.transform.position = At(0, 1.27f, 3.25f);
            Aim(Vector3.forward, false, "low curb before the landing");
            railing.transform.position = At(0, 2.74f, 3.25f);
            Aim(Vector3.forward, false, "overhead bar before the landing");
            railing.isTrigger = true;
            Aim(Vector3.forward, true, "water trigger");
            walk.transform.position = At(0, 1.06f, -4.74f);
            Aim(-Vector3.forward, true, "stern");
            walk.size = new Vector3(1.5f, .2f, 6);
            walk.transform.position = At(-2.13f, 1.06f, 0);
            Aim(-Vector3.right, true, "port");
            walk.transform.position = At(2.13f, 1.06f, 0);
            Aim(Vector3.right, true, "starboard");
            walk.transform.position = At(4, 1.06f, 0);
            Aim(Vector3.right, false, "out of range");
            walk.transform.position = At(2.13f, 1.86f, 0);
            Aim(Vector3.right, false, "high deck");
            Object.DestroyImmediate(walk.gameObject);
            Aim(Vector3.right, false, "open water");
            Debug.Log("WATER_DISEMBARK_OK bearings=4 trigger=ignored rejects=5");
            var lamps = new GameObject(Water.WaterFixtures.Vehicle);
            lamps.SetActive(false);
            lamps.transform.SetParent(craft, false);
            var beam = new GameObject("Front").AddComponent<Light>();
            beam.transform.SetParent(lamps.transform, false);
            beam.type = LightType.Spot;
            beam.range = 26;
            beam.spotAngle = 49;
            void Validate(bool mobile) => Water.WaterFixtures.Check(lamps.transform, mobile);
            void RejectLight(string reason, bool mobile = true)
            {
                try { Validate(mobile); }
                catch (System.IO.InvalidDataException) { return; }
                throw new Exception("Unexpected light accepted: " + reason);
            }
            Validate(true);
            RejectLight("headlight on quay", false);
            beam.transform.localPosition = new Vector3(0, 0, 10);
            RejectLight("beam away from vehicle");
            beam.transform.localPosition = Vector3.zero;
            beam.type = LightType.Directional;
            RejectLight("extra sun");
            beam.type = LightType.Point;
            RejectLight("point range");
            beam.range = 6;
            Validate(false);
            lamps.SetActive(true);
            RejectLight("already on");
            lamps.SetActive(false);
            lamps.AddComponent<MeshFilter>();
            RejectLight("incomplete lens");
            lamps.AddComponent<MeshRenderer>();
            Validate(true);
            RejectLight("vehicle mesh on quay", false);
            Debug.Log("WATER_LIGHT_OK rejects=7 vehicle=2 quay=1");
            Debug.Log("WATER_FOOTING_OK rejects=5 exit=2");
            Debug.Log("WATER_SURVEY_OK rotated=1 rejects=4 trigger=ignored");
        }
    }
}
