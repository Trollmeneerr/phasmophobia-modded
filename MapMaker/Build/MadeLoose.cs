using System;
using System.Collections.Generic;
using Il2Cpp;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Lets players pick up a thing that is only decoration in the game: it hangs on an unseen children's book of Test_Level, which does
    /// the picking up, the throwing and the network. See <see cref="Handling.IsMadeLoose"/>.
    /// </summary>
    internal sealed class MadeLoose
    {
        private const string Book = "book1"; // the simplest loose thing there is: one box and no scripts of its own
        private const float Fall = 0.01f;
        private readonly Cloner _cloner;
        private readonly LooseThings _things;
        private readonly List<string> _failed = new();
        private int _made;

        public MadeLoose(Cloner cloner, LooseThings things) => (_cloner, _things) = (cloner, things);

        /// <param name="look">The decoration in its place. It becomes a part of what is given back.</param>
        /// <returns>What can be picked up, or the decoration itself when that didn't work.</returns>
        public GameObject Hang(ItemData item, GameObject look)
        {
            GameObject template = null;
            try
            {
                Transform book = _things.Find(Catalog.Get(Book).Path) ?? throw new InvalidOperationException("no " + Book);
                template = _cloner.Spare(book.gameObject);
                var foot = new Vector3(item.X, item.Y + Layout.BaseOf(item.Floor), item.Z);
                template.transform.SetPositionAndRotation(foot, Quaternion.Euler(0f, item.Angle, 0f));
                template.transform.localScale = Vector3.one;
                foreach (Renderer own in template.GetComponentsInChildren<Renderer>(true)) own.enabled = false;
                BoxCollider hard = template.GetComponent<BoxCollider>();
                Rigidbody body = template.GetComponent<Rigidbody>();
                if (hard == null || body == null || template.GetComponent<Prop>() == null) throw new InvalidOperationException(Book + " is different in this version of the game");
                body.mass = Handling.Mass(item);
                // The box it has already may be known to its scripts, so that one stays and gets another size.
                foreach (SolidBox b in Handling.Grip(item))
                {
                    if (hard == null) hard = template.AddComponent<BoxCollider>();
                    hard.center = new Vector3(b.X0 + b.X1, b.Y0 + b.Y1, b.Z0 + b.Z1) / 2f;
                    hard.size = new Vector3(b.X1 - b.X0, b.Y1 - b.Y0, b.Z1 - b.Z0);
                    hard = null;
                }
                // Before it wakes up, so that its scripts find all of it. Its own colliders are hollow, and can't move.
                World.Sleep.OnlyLooks(look);
                foreach (Collider old in look.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(old);
                look.transform.SetParent(template.transform, true);
                GameObject held = _cloner.Place(template, item.Asset, Quaternion.identity, Vector3.zero, foot + Vector3.up * Fall, item.Angle, 1f);
                if (held.GetComponent<Prop>() != null) _made++; else _failed.Add($"{item.Asset}: no network ID left");
                return held;
            }
            catch (Exception ex)
            {
                _failed.Add($"{item.Asset} ({ex.Message})");
                look.transform.SetParent(_cloner.Parent, true);
                return look;
            }
            finally { if (template != null) Object.DestroyImmediate(template); }
        }

        public void Tell(int still)
        {
            if (_made + _failed.Count + still == 0) return;
            string text = $"decoration that can be picked up: {_made}{(still > 0 ? $"; {still} can't, as there are too many things that move" : "")}, {_failed.Count} failed";
            if (_failed.Count == 0) Core.Log("CHECK OK  " + text); else Core.Fail($"CHECK BAD {text}: {World.Packs.Some(_failed)}");
        }
    }
}
