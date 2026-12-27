using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MapMaker.Data
{
    /// <summary>
    /// The finish on the outer walls: boards on the corners, frames around windows and front doors, sills, a band between
    /// floors, and a cover on the edge of a flat roof. Only to look at, and two models for the whole house, so it hardly costs anything.
    /// </summary>
    public sealed class Facade
    {
        // How far each comes out of the wall. All different, or two in the same place would flicker.
        private const float Frieze = 0.02f, Frame = 0.032f, DoorFrame = 0.04f, Corner = 0.05f, Band = 0.06f, Sill = 0.1f;
        private const float Plinth = 0.3f, Post = 0.1f, PorchHalf = 0.95f, PorchDeep = 1.35f, PorchTop = 2.35f;

        public readonly Model White = new(), Stone = new();

        /// <returns>Null for a map without an outside of its own.</returns>
        public static Facade Of(MapData map) => map.Shell == null ? null : new Facade(map);

        /// <summary>Everything it depends on: with the same text it looks the same.</summary>
        public static string KeyOf(MapData map) => map.Shell == null ? "" :
            $"{map.Shell} {map.Roof} {string.Join(" ", map.Rooms.Select(r => $"{r.X} {r.Z} {r.Width} {r.Depth} {r.Floor}"))} {string.Join(" ", map.WallParts.Select(p => $"{p.Kind} {p.AlongZ} {p.X} {p.Z} {p.Floor} {p.Width} {p.Height} {p.Sill} {p.Roll} {p.Style}"))}";

        private Facade(MapData map)
        {
            bool sloping = Roof.Parts(map.Roof).kind is Roof.Hip or Roof.Gable, flat = Roof.Parts(map.Roof).kind == Roof.Flat;
            bool boards = Looks.Wall(map.Shell).Group != "Brick and stone"; // those have no boards on their corners
            foreach (var (floor, alongZ, line, outward, a, b) in Layout.OuterWalls(map))
            {
                if (floor < 0) continue;
                float up = Layout.BaseOf(floor), low = floor == 0 ? Plinth : 0f, high = sloping ? Roof.Bottom : Layout.Height;
                bool first = Ends(map, floor, alongZ, line, outward, a - 0.05f), last = Ends(map, floor, alongZ, line, outward, b + 0.05f);
                void Side(Model to, float from, float until, float y0, float y1, float thick) =>
                    Along(to, alongZ, line, outward, from - (first && from == a ? Layout.Half + thick : 0f), until + (last && until == b ? Layout.Half + thick : 0f), Layout.Half, Layout.Half + thick, up + y0, up + y1);
                if (first && boards) Along(White, alongZ, line, outward, a - Layout.Half - Corner, a + 0.05f, Layout.Half, Layout.Half + Corner, up + low, up + high);
                if (last && boards) Along(White, alongZ, line, outward, b - 0.05f, b + Layout.Half + Corner, Layout.Half, Layout.Half + Corner, up + low, up + high);
                if (floor > 0) Side(White, a, b, Layout.Height - Layout.Storey, 0f, Band);
                foreach (var (from, to) in Shell.Open(map, floor + 1, alongZ, line, outward, a, b))
                {
                    if (sloping) Side(White, from, to, Layout.Height - 0.08f, high, Frieze);
                    if (flat) Along(Stone, alongZ, line, outward, from - (from == a && !Shell.Above(map, floor, alongZ, line, a - 0.15f) ? Layout.Half + 0.09f : 0f), to + (to == b && !Shell.Above(map, floor, alongZ, line, b + 0.15f) ? Layout.Half + 0.09f : 0f), -Layout.Half - 0.04f, Layout.Half + 0.09f, up + Shell.EdgeTop, up + Shell.EdgeTop + 0.05f);
                }
            }
            foreach (WallPart part in map.WallParts)
            {
                if (part.Floor < 0 || part.Kind is not (WallKind.Window or WallKind.Door or WallKind.Passage) || Layout.Problem(map, part) != null) continue;
                var (west, east) = Layout.Sides(map, part);
                if (west == null == (east == null)) continue; // between two rooms
                Around(part, west == null ? -1 : 1);
            }
        }

        private void Around(WallPart part, int outward)
        {
            float up = Layout.BaseOf(part.Floor);
            void Piece(Model to, float a, float b, float near, float far, float y0, float y1) => Along(to, part.AlongZ, part.Line, outward, part.At + a, part.At + b, near, far, up + y0, up + y1);
            void Arch(float half, float low, float high, float thick)
            {
                Piece(White, -half - 0.1f, -half, Layout.Half, Layout.Half + thick, low, high);
                Piece(White, half, half + 0.1f, Layout.Half, Layout.Half + thick, low, high);
                Piece(White, -half - 0.11f, half + 0.11f, Layout.Half, Layout.Half + thick + 0.01f, high, high + 0.12f);
            }
            if (part.Kind == WallKind.Window)
            {
                if (Windows.Get(part.Style).Round) return;
                WindowSize size = Windows.SizeOf(part);
                Arch(size.Width / 2f, size.Sill, size.Sill + size.Height, Frame);
                Piece(Stone, -size.Width / 2f - 0.14f, size.Width / 2f + 0.14f, Layout.Half, Layout.Half + Sill, size.Sill - 0.06f, size.Sill);
                return;
            }
            // The frame of a door itself comes a little out of its hole.
            bool door = part.Kind == WallKind.Door && !Doors.IsGarage(part);
            Arch(door ? 0.58f : Layout.WidthOf(part) / 2f, 0f, Layout.HeightOf(part) + (door ? 0.08f : 0f), DoorFrame);
            if (!door || part.Floor != 0) return;
            // A foot and a head on both posts of the porch, and an edge around its roof.
            const float wider = 0.03f;
            foreach (float at in new[] { -PorchHalf, PorchHalf - Post })
            {
                Piece(White, at - wider, at + Post + wider, PorchDeep - Post - wider, PorchDeep + wider, 0f, 0.14f);
                Piece(White, at - wider, at + Post + wider, PorchDeep - Post - wider, PorchDeep + wider, PorchTop - 0.1f, PorchTop - 0.001f);
            }
            Piece(Stone, -PorchHalf - 0.05f, PorchHalf + 0.05f, Layout.Half, PorchDeep + 0.05f, PorchTop + 0.1f, PorchTop + 0.14f);
        }

        /// <summary>Whether the house has a corner there: the wall doesn't go on, and no other one comes towards you.</summary>
        private static bool Ends(MapData map, int floor, bool alongZ, float line, int outward, float at)
        {
            float inside = line - outward * 0.05f, outside = line + outward * 0.05f;
            return !map.Rooms.Exists(r => r.Floor == floor && (alongZ ? r.Contains(inside, at) || r.Contains(outside, at) : r.Contains(at, inside) || r.Contains(at, outside)));
        }

        private static void Along(Model to, bool alongZ, float line, int outward, float a, float b, float near, float far, float y0, float y1)
        {
            float l0 = MathF.Min(line + outward * near, line + outward * far), l1 = MathF.Max(line + outward * near, line + outward * far);
            if (alongZ) to.Box(new Vector3(l0, y0, a), new Vector3(l1, y1, b)); else to.Box(new Vector3(a, y0, l0), new Vector3(b, y1, l1));
        }
    }
}
