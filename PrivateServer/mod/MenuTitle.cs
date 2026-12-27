using System;
using Il2CppTMPro;
using UnityEngine;

namespace PrivateServer
{
    /// <summary>
    /// Writes "(Modded)", or "(Modded, no server)", behind the title on the main menu board. The title itself is part of a picture, so this is
    /// a copy of the unused text object on the same banner, placed in the free space to the right.
    /// </summary>
    internal static class MenuTitle
    {
        private const string Root = "---------- Systems ---------";
        private const string Banner = "---------- UI -----------/UI Canvases/Wall Corkboard/Main Menu UI Canvas - DISABLE FOR BAKE/Main Menu/Title tape";
        private const string LabelName = "Modded label";

        public static void Apply()
        {
            try
            {
                Transform banner = GameObject.Find(Root)?.transform.Find(Banner);
                Transform original = banner?.Find("Text (TMP)");
                if (original == null)
                {
                    ModLog.Error("Main menu title not found, so it has no (Modded) label.");
                    return;
                }
                if (banner.Find(LabelName) != null) return;

                GameObject label = UnityEngine.Object.Instantiate(original.gameObject, banner);
                label.name = LabelName;
                // The game's font switcher would change the font back.
                Component fonts = label.GetComponent("LocalisationFonts");
                if (fonts != null) UnityEngine.Object.DestroyImmediate(fonts);

                // The banner is a vertical picture turned on its side: its "up" is right on screen.
                RectTransform area = label.GetComponent<RectTransform>();
                area.localRotation = Quaternion.Euler(0f, 0f, 90f);
                area.pivot = new Vector2(0f, 0.5f);
                area.sizeDelta = new Vector2(54f, 18f);
                area.anchoredPosition = new Vector2(0f, 0.039f);

                TextMeshProUGUI text = label.GetComponent<TextMeshProUGUI>();
                foreach (TMP_FontAsset font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                    if (font.name == "CaveatBrush-Regular") text.font = font;
                text.text = Core.Active == null ? "(Modded, no server)" : "(Modded)";
                text.color = Color.white;
                text.alignment = TextAlignmentOptions.Left;
                text.enableWordWrapping = false;
                text.enableAutoSizing = true;
                text.fontSizeMin = 4f;
                text.fontSizeMax = 17f;
                label.SetActive(true);
            }
            catch (Exception ex)
            {
                ModLog.Error($"Could not add the (Modded) label: {ex.Message}");
            }
        }
    }
}
