using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// The colours of the launcher. UserData/Theme.txt has the player's choice, one word that also counts for the map editor
/// and the other mods (Shared/ModTheme.cs). The colours are those of MapMaker/Editor/Theme.cs.
/// </summary>
internal sealed class Look
{
    public static readonly string[] Ids = { "phasmophobia", "blender", "blue" }, Names = { "Phasmophobia", "Blender", "Blue" };

    /// <summary>
    /// By their names in Window.xaml, 0xRRGGBB. "Accent" is the main button and what is on, with "OnAccent" for what is written on it.
    /// "Soft" is the same colour for small buttons, and "Shade" what lies over the window behind a question.
    /// </summary>
    public readonly Dictionary<string, int> Colours;

    private Look(int page, int surface, int inset, int raised, int line, int lineStrong, int edge, int text, int body, int muted, int accent, int accentHover, int onAccent,
        int soft, int softHover, int softLine, int accentText, int ice, int ok, int warn, int bad)
    {
        Colours = new Dictionary<string, int>
        {
            { "Page", page }, { "Surface", surface }, { "Inset", inset }, { "Raised", raised }, { "Line", line }, { "LineStrong", lineStrong }, { "Edge", edge },
            { "Text", text }, { "Body", body }, { "Muted", muted }, { "Accent", accent }, { "AccentHover", accentHover }, { "OnAccent", onAccent },
            { "Soft", soft }, { "SoftHover", softHover }, { "SoftLine", softLine }, { "AccentText", accentText }, { "Ice", ice }, { "Ok", ok }, { "Warn", warn }, { "Bad", bad }
        };
    }

    private static readonly Look[] All =
    {
        new Look(0x0C0D10, 0x181A1A, 0x0C0D10, 0x2A3034, 0x2A3034, 0x404B50, 0x6C8085, 0xE3FBFF, 0xC7E4E9, 0xA0B8BC, 0xF6B610, 0xFFC83D, 0x1D1604,
            0x1D1604, 0x523C04, 0xCA932B, 0xDDA63A, 0xF6B610, 0x52CD8A, 0xF2DC7C, 0xF0787A),
        new Look(0x1D1D1D, 0x303030, 0x1D1D1D, 0x545454, 0x3D3D3D, 0x545454, 0x8C8C8C, 0xFFFFFF, 0xE6E6E6, 0xB4B4B4, 0x4772B3, 0x4A76B8, 0xFFFFFF,
            0x334D80, 0x3F5F9C, 0x4772B3, 0xA6C6F2, 0xFFA028, 0x8BDC00, 0xF0C040, 0xFF7480),
        new Look(0x040507, 0x0B0D12, 0x050609, 0x161A23, 0x1B202B, 0x39435A, 0x6B7690, 0xFAFAFA, 0xD4D4D8, 0xA1A1AA, 0x2563EB, 0x1D4ED8, 0xFFFFFF,
            0x0E1A36, 0x172A57, 0x223B75, 0x7DB0FF, 0x1FBDF5, 0x4ADE80, 0xFBBF24, 0xF87171)
    };

    /// <summary>The colours of a theme; those of the first one when there is no such theme.</summary>
    public static Look Of(string id) { return All[Math.Max(0, Array.IndexOf(Ids, id))]; }

    private static string Saved(string modded) { return Path.Combine(modded, @"UserData\Theme.txt"); }

    /// <summary>The player's choice. The first theme when there is none, or not a known one.</summary>
    public static string Read(string modded)
    {
        try
        {
            var file = new FileInfo(Saved(modded));
            string id = file.Exists && file.Length < 100 ? File.ReadAllText(file.FullName).Trim().ToLowerInvariant() : "";
            return Array.IndexOf(Ids, id) >= 0 ? id : Ids[0];
        }
        catch (IOException) { return Ids[0]; }
        catch (UnauthorizedAccessException) { return Ids[0]; }
    }

    public static void Save(string modded, string id)
    {
        if (Array.IndexOf(Ids, id) < 0) throw new ArgumentException("There is no such theme.");
        ModFiles.WriteText(Saved(modded), id);
    }
}
