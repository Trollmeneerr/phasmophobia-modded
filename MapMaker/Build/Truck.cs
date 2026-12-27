using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;

namespace MapMaker.Build
{
    /// <summary>
    /// Puts the real truck of Test_Level somewhere else, with everything in it: one object above it is moved, so that nothing
    /// changes for its doors, hooks, screens and spawn points. In a match that is done before anything of the level starts.
    /// Things that can be picked up (the key, the clipboards) left the truck when the level woke up, so they are taken along
    /// one by one. Tools/HOW-OUTSIDE.md
    /// </summary>
    internal sealed class Truck
    {
        private const string Name = "MediumTruck01_Anim";
        private const int Alive = 12; // how many places on the way to each door are looked at, at most

        private readonly Transform _area, _truck;
        private readonly List<(Transform thing, Vector3 at, Quaternion turn)> _loose = new();
        private Transform _all;
        private TruckPlace _now = TruckPlace.Usual;

        private static Truck _playing;

        /// <summary>The truck of this match, with everything in it, or null.</summary>
        public static Transform InMatch { get; private set; }

        public Truck(Level level)
        {
            _area = level.TruckArea;
            _truck = _area.Find(Name); // a truck at its usual place can do without
            Area inside = TruckPlace.Usual.Body;
            foreach (GameObject root in level.Scene.GetRootGameObjects())
            {
                Vector3 at = root.transform.position;
                if (at.x > inside.X0 && at.x < inside.X1 && at.z > inside.Z0 && at.z < inside.Z1 && at.y is > 0.3f and < 4f) _loose.Add((root.transform, at, root.transform.rotation));
            }
        }

        /// <summary>For a match: moves it, and remembers it for the check later on.</summary>
        public static void ForMatch(Level level, MapData map)
        {
            (_playing, InMatch) = (null, null);
            var truck = new Truck(level);
            InMatch = truck._truck;
            truck.Put(TruckPlace.Of(map));
            _playing = truck;
        }

        public void Put(TruckPlace place)
        {
            if (place == _now) return;
            if (_truck == null) throw new InvalidOperationException($"\"{Name}\" isn't in this version of the game, so the truck can't be moved");
            if (_all == null)
            {
                _all = new GameObject("MapMaker Truck").transform;
                _all.SetParent(_area, false);
                _all.SetPositionAndRotation(new Vector3(TruckPlace.Usual.X, 0f, TruckPlace.Usual.Z), Quaternion.identity);
                _truck.SetParent(_all, true);
            }
            _now = place;
            Quaternion turn = Quaternion.Euler(0f, place.Angle, 0f);
            _all.SetPositionAndRotation(new Vector3(place.X, 0f, place.Z), turn);
            foreach (var (thing, at, was) in _loose)
            {
                if (thing == null) continue;
                var (x, z) = place.At(at.x, at.z);
                thing.SetPositionAndRotation(new Vector3(x, at.y, z), turn * was);
            }
            Physics.SyncTransforms(); // what follows asks its colliders where they are
        }

        /// <summary>In a match, when it runs: whether the truck and all that belongs in it are where the map has them, and whether a player can walk to every front door.</summary>
        public static void Check(MapData map)
        {
            if (_playing is not { } truck || map == null || truck._truck == null) return;
            _playing = null; // once
            TruckPlace place = TruckPlace.Of(map);
            Area body = place.Body;
            bool In(Vector3 p) => p.x > body.X0 - 0.3f && p.x < body.X1 + 0.3f && p.z > body.Z0 - 0.3f && p.z < body.Z1 + 0.3f;
            Vector3 at = truck._truck.position;
            float off = Mathf.Abs(at.x - place.X) + Mathf.Abs(at.z - place.Z), angle = Mathf.Abs(Mathf.DeltaAngle(truck._truck.eulerAngles.y, 270f + place.Angle));
            Transform spawns = truck._truck.Find("_Gameplay_Objects/_SpawnPoints");
            int points = 0, inside = 0, left = 0;
            for (int n = 0; spawns != null && n < spawns.childCount; n++) { points++; if (In(spawns.GetChild(n).position)) inside++; }
            foreach (var (thing, _, _) in truck._loose) if (thing != null && !In(thing.position)) left++; // a player can hold one already
            CCTVTruckTrigger zone = truck._truck.GetComponentInChildren<CCTVTruckTrigger>(true);
            bool good = off < 0.05f && angle < 1f && points > 0 && inside == points && zone != null && In(zone.GetComponent<Collider>().bounds.center);
            Say(good, $"truck: at ({at.x:0.00}, {at.z:0.00}), {off:0.00} m and {angle:0} degrees from its place in the map ({place}{(place.IsUsual ? ", the usual one" : "")}); {inside} of {points} places where players begin are in it, {truck._loose.Count} loose things came along, {left} of them aren't in it now");
            if (place.Problem(map) is { } problem) Core.Fail("CHECK BAD the truck can't stand here: " + problem);
            Walk(map);
        }

        private static void Walk(MapData map)
        {
            Walkway way = Surroundings.WayOf(map);
            if (!way.Reaches) { Core.Fail("CHECK BAD the way from the truck: it can't reach every front door"); return; }
            var blocked = new List<string>();
            int looked = 0;
            for (int n = 0; n < way.Doors.Count; n++)
            {
                List<(float x, float z)> path = way.PathTo(n);
                int step = Math.Max(1, path.Count / Alive);
                for (int i = 0; i < path.Count; i += step)
                {
                    var (x, z) = path[i];
                    looked++;
                    foreach (RaycastHit hit in Physics.RaycastAll(new Vector3(x, 1.9f, z), Vector3.down, 1.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        if (hit.collider != null && hit.collider.GetComponentInParent<Player>() == null) { blocked.Add($"{hit.collider.name} at ({x:0.0}, {z:0.0})"); break; }
                }
            }
            Say(blocked.Count == 0, $"the way from the truck to {way.Doors.Count} front door(s): {looked} places looked at, {(blocked.Count == 0 ? "nothing in the way" : "in the way: " + World.Packs.Some(blocked.Distinct().ToList()))}");
        }

        private static void Say(bool good, string text) { if (good) Core.Log("CHECK OK  " + text); else Core.Fail("CHECK BAD " + text); }

        /// <summary>The match is over.</summary>
        public static void Forget() => (_playing, InMatch) = (null, null);
    }
}
