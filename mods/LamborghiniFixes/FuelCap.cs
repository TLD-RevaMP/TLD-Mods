using System.Linq;
using UnityEngine;

namespace LamborghiniFixes
{
    // The fuel cap. The filler sits in the floor of the left side intake, but the only cap the car came with is Car10's
    // flap, switched off and still at Car10's right rear, and the cap's switch moves nothing. A screw cap (the game's
    // own cap model, in dark metal) sits on the filler and is set down beside it when opened.
    internal static class FuelCap
    {
        // The filler's axis in the car's frame, measured off the mesh of its opening (20 points in one plane): it faces
        // up and outward, 51 degrees above level.
        private static readonly Vector3 Axis = new Vector3(-0.634f, 0.773f, -0.003f).normalized;
        private const float NeckRim = 0.0118f;      // the neck's rim stands this far over the opening's plane
        private const float Skirt = 0.005f;         // the cap reaches this far down over the rim
        private const float NeckRadius = 0.0242f;

        internal static void Make(Transform car, GameObject radiator)
        {
            var hole = car.Find("car11/tank hole object"); var stuff = car.Find("CarStuff"); var use = car.Find("CarStuff/TankCap/TankCap");
            var src = radiator.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.sharedMesh && m.sharedMesh.name == "CapModel");
            if (!hole || !stuff || !use || !src) { Plugin.Log.LogWarning("fuel cap: parts of it are missing"); return; }
            var opening = car.InverseTransformPoint(hole.TransformPoint(hole.GetComponent<MeshFilter>().sharedMesh.bounds.center));

            var cap = new GameObject("FuelCap").transform; cap.SetParent(stuff, false);
            cap.gameObject.AddComponent<MeshFilter>().sharedMesh = src.sharedMesh;
            var dark = car.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).FirstOrDefault(m => m && m.name.StartsWith("darkmetal1"));
            cap.gameObject.AddComponent<MeshRenderer>().sharedMaterial = dark ? dark : src.GetComponent<MeshRenderer>().sharedMaterial;

            // the model's top is its local +Z; a little wider than the neck it closes
            var b = src.sharedMesh.bounds;
            float scale = (NeckRadius + 0.004f) / Mathf.Max(b.extents.x, b.extents.y);
            cap.localScale = Vector3.one * scale;
            // local X runs forward along the intake's floor
            var rot = Quaternion.LookRotation(Axis, Vector3.Cross(Axis, Vector3.forward));
            Vector3 At(Vector3 foot) => foot - rot * (new Vector3(b.center.x, b.center.y, b.min.z) * scale);      // the model's foot on a point

            Transform Pose(string name, Vector3 foot)
            {
                var t = new GameObject(name).transform; t.SetParent(stuff, false);
                t.SetPositionAndRotation(car.TransformPoint(At(foot)), car.rotation * rot);
                return t;
            }
            var closed = Pose("FuelCapClosed", opening + Axis * (NeckRim - Skirt));
            var open = Pose("FuelCapOpen", opening + Vector3.forward * 0.06f);      // set down on the intake's floor, in front of the filler
            cap.SetPositionAndRotation(closed.position, closed.rotation);
            var u = use.GetComponent<usablescript>();
            if (u.turnButtons != null && u.turnButtons.Count > 0) { u.turnButtons[0].T = cap; u.turnButtons[0].states = new[] { closed, open }; }
        }
    }
}
