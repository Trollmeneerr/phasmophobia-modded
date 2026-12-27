using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MapMaker.World
{
    /// <summary>
    /// The line around the chosen object. It is drawn in one colour a few pixels to every side in a see-through picture,
    /// and then wiped out of its own middle; what is left is a line around it. That picture goes over the screen.
    /// </summary>
    internal sealed class Outline
    {
        private readonly CommandBuffer _todo = new() { name = "MapMaker outline" };
        private readonly Material _wipe;
        private readonly Dictionary<Color, Material> _inks = new();
        private RenderTexture _picture;
        private bool _upsideDown, _filled;
        private int _checks;

        /// <summary>False when it can't be done on this PC; the editor then draws boxes.</summary>
        public bool Works { get; private set; }

        public Outline()
        {
            _wipe = Flat(Color.clear);
            Works = _wipe != null;
            if (!Works) Core.Fail("CHECK BAD the outline's shader isn't there; boxes are drawn instead");
        }

        /// <summary>Unity's plain colour shader, set to replace what is there.</summary>
        public static Material Flat(Color color, bool blend = false)
        {
            Shader shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null) return null;
            var flat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            flat.SetInt("_SrcBlend", (int)(blend ? BlendMode.SrcAlpha : BlendMode.One));
            flat.SetInt("_DstBlend", (int)(blend ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            flat.SetInt("_Cull", (int)CullMode.Off);
            flat.SetInt("_ZWrite", 0);
            flat.SetInt("_ZTest", (int)CompareFunction.Always);
            flat.SetColor("_Color", color);
            return flat;
        }

        /// <param name="things">Later ones go over earlier ones.</param>
        public void Render(Camera camera, params ((Renderer look, int parts)[] looks, Color color, float thick)[] things)
        {
            _filled = false;
            if (!Works) return;
            int w = camera.pixelWidth, h = camera.pixelHeight;
            var chosen = things.Select(t => (looks: t.looks.Where(l => l.look != null && l.look.gameObject.activeInHierarchy).ToList(), t.color, t.thick)).Where(t => t.looks.Count > 0).ToList();
            if (chosen.Count == 0 || w < 8 || h < 8) return;
            RenderTexture before = RenderTexture.active;
            try
            {
                if (_picture == null || _picture.width != w || _picture.height != h)
                {
                    if (_picture != null) { _picture.Release(); Object.Destroy(_picture); }
                    _picture = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
                    _picture.Create();
                }
                Matrix4x4 view = camera.worldToCameraMatrix, lens = camera.projectionMatrix;
                if (_upsideDown) lens.SetRow(1, lens.GetRow(1) * -1f);
                _todo.Clear();
                _todo.SetRenderTarget(new RenderTargetIdentifier(_picture));
                _todo.ClearRenderTarget(false, true, Color.clear);
                foreach (var (looks, color, thick) in chosen)
                {
                    if (!_inks.TryGetValue(color, out Material ink)) _inks[color] = ink = Flat(color);
                    for (int n = 0; n < 12; n++)
                    {
                        float a = n * Mathf.PI / 6f;
                        Matrix4x4 moved = lens;
                        moved.SetRow(0, lens.GetRow(0) + lens.GetRow(3) * (2f * thick * Mathf.Cos(a) / w));
                        moved.SetRow(1, lens.GetRow(1) + lens.GetRow(3) * (2f * thick * Mathf.Sin(a) / h));
                        _todo.SetViewProjectionMatrices(view, moved);
                        Shape(looks, ink);
                    }
                    _todo.SetViewProjectionMatrices(view, lens);
                    Shape(looks, _wipe);
                }
                Graphics.ExecuteCommandBuffer(_todo);
                _filled = true;
                if (_checks < 40) Check(camera, chosen[^1].looks.ConvertAll(l => l.look));
            }
            catch (Exception ex)
            {
                Works = _filled = false;
                Core.Fail("CHECK BAD the outline doesn't work, boxes are drawn instead: " + ex.Message);
            }
            finally { RenderTexture.active = before; }
        }

        private void Shape(List<(Renderer look, int parts)> looks, Material with)
        {
            foreach (var (look, parts) in looks)
                for (int part = 0; part < parts; part++) _todo.DrawRenderer(look, with, part, 0);
        }

        /// <summary>
        /// Looks once whether the line is where the object is. Pictures can be upside down, depending on the graphics card's
        /// system; and nobody would see from the log that there is no line at all.
        /// </summary>
        private void Check(Camera camera, List<Renderer> looks)
        {
            Bounds around = looks[0].bounds;
            foreach (Renderer look in looks) around.Encapsulate(look.bounds);
            Vector3 at = camera.WorldToViewportPoint(around.center);
            // Only a clear case: in the picture, not cut off, and not in the middle of its height.
            if (at.z < 1f || at.x < 0.2f || at.x > 0.8f || at.y < 0.12f || at.y > 0.88f || Mathf.Abs(at.y - 0.5f) < 0.08f) return;
            _checks++;
            RenderTexture.active = _picture;
            var copy = new Texture2D(_picture.width, _picture.height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0f, 0f, copy.width, copy.height), 0, 0);
            copy.Apply();
            double sum = 0;
            int found = 0;
            for (int y = 0; y < copy.height; y += 3)
                for (int x = 0; x < copy.width; x += 3)
                    if (copy.GetPixel(x, y).a > 0.5f) { sum += y; found++; }
            float height = found == 0 ? -1f : (float)(sum / found) / copy.height;
            Object.Destroy(copy);
            if (found == 0) { if (_checks >= 3) { Works = _filled = false; Core.Fail("CHECK BAD no outline to be seen; boxes are drawn instead"); } return; }
            _upsideDown = Mathf.Abs(1f - height - at.y) < Mathf.Abs(height - at.y);
            _checks = 1000;
            float off = Mathf.Abs((_upsideDown ? 1f - height : height) - at.y);
            Core.Log($"CHECK {(off < 0.1f ? "OK " : "BAD")} outline: {found * 9} pixels, {off * 100f:0} % of the picture beside the object{(_upsideDown ? ", turned over" : "")}");
        }

        /// <summary>Over the 3D picture; only while Unity draws the interface.</summary>
        public void Draw(Rect area)
        {
            if (!_filled || _picture == null) return;
            // Not DrawTextureWithTexCoords: the game doesn't have it, and what is there instead closes the game without a word.
            GUI.DrawTexture(area, _picture, ScaleMode.StretchToFill, true);
        }

        public void Dispose()
        {
            if (_picture != null) { _picture.Release(); Object.Destroy(_picture); }
            foreach (Material ink in _inks.Values) Object.Destroy(ink);
            if (_wipe != null) Object.Destroy(_wipe);
            _todo.Release();
        }
    }
}
