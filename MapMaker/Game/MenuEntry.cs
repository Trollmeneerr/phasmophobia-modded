using System;
using HarmonyLib;
using Il2Cpp;
using Il2CppDoozy.Runtime.UIManager.Containers;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapMaker.Game
{
    /// <summary>
    /// The buttons "Map Editor" and "Custom Maps" on the main menu board. They stand beside Training, as the user asked. The
    /// board has no free space there, so that photo is cut in three.
    /// </summary>
    internal static class MenuEntry
    {
        private const string Root = "---------- Systems ---------", Name = "MapMaker button", MapsName = "MapMaker maps button";
        private const string Menu = "---------- UI -----------/UI Canvases/Wall Corkboard/Main Menu UI Canvas - DISABLE FOR BAKE/Main Menu";
        // In the board's own units; the game's photos have a shadow of this width around their white edge.
        private const float Width = 0.046f, Shadow = 0.0023f, Edge = 0.0008f;
        private static Action _undo;
        private static ConnectToServer _connect;

        /// <returns>False when the menu isn't there (yet).</returns>
        public static bool Add()
        {
            Transform menu = GameObject.Find(Root)?.transform.Find(Menu);
            Transform buttons = menu?.Find("Buttons");
            RectTransform training = buttons?.Find("Training button")?.GetComponent<RectTransform>();
            ConnectToServer connect = menu?.GetComponent<ConnectToServer>();
            Image photo = training?.GetComponent<Image>();
            RectTransform label = training?.Find("Text (TMP)")?.GetComponent<RectTransform>();
            if (connect == null || photo?.sprite == null || label == null) return false;
            if (buttons.Find(Name) != null) return true;

            Vector2 oldAt = training.anchoredPosition, oldSize = training.sizeDelta, oldLabel = label.anchoredPosition, oldLabelSize = label.sizeDelta;
            Sprite oldPhoto = photo.sprite;
            TextMeshProUGUI own = label.GetComponent<TextMeshProUGUI>();
            (float size, float least, float most, bool fits, bool wraps) = (own.fontSize, own.fontSizeMin, own.fontSizeMax, own.enableAutoSizing, own.enableWordWrapping);
            TMP_FontAsset font = null;
            foreach (TMP_FontAsset each in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if (each.name == "CaveatBrush-Regular") font = each;
            Button example = buttons.Find("Multiplayer button")?.GetComponent<Button>();

            var (editor, _) = PhotoButton(Name, 1, "Map Editor", () => MenuMaps.Leave(World.EditorWorld.Open));
            var (maps, mapsText) = PhotoButton(MapsName, 0, "Custom Maps", MenuMaps.Toggle);

            // The Training photo now ends where the new buttons start.
            float left = oldSize.x - Shadow - 2f * Width;
            Rect full = oldPhoto.textureRect;
            photo.sprite = Cut(oldPhoto, new Rect(full.x, full.y, full.width * left / oldSize.x, full.height));
            training.sizeDelta = new Vector2(left, oldSize.y);
            training.anchoredPosition = oldAt - new Vector2((oldSize.x - left) / 2f, 0f);
            // Its text starts at the same place, and is smaller when it doesn't fit.
            float start = oldSize.x / 2f + oldLabel.x - oldLabelSize.x * label.localScale.x / 2f, wide = left - start - 0.003f;
            label.sizeDelta = new Vector2(wide / label.localScale.x, oldLabelSize.y);
            label.anchoredPosition = new Vector2(start + wide / 2f - left / 2f, oldLabel.y);
            Shrink(own, size);

            editor.SetActive(true);
            maps.SetActive(true);
            _undo = () =>
            {
                MenuMaps.Remove();
                if (editor != null) Object.Destroy(editor);
                if (maps != null) Object.Destroy(maps);
                if (training == null) return;
                photo.sprite = oldPhoto;
                training.sizeDelta = oldSize;
                training.anchoredPosition = oldAt;
                label.anchoredPosition = oldLabel;
                label.sizeDelta = oldLabelSize;
                (own.enableAutoSizing, own.fontSizeMin, own.fontSizeMax, own.enableWordWrapping) = (fits, least, most, wraps);
                own.fontSize = size;
            };
            MenuMaps.Attach(menu, mapsText.font, to => { if (mapsText != null) mapsText.text = to; });
            _connect = connect;
            Core.Log("Added the Map Editor and Custom Maps buttons to the main menu");
            return true;

            // One of the new photos; still inactive. Place 0 is on the right, 1 beside it.
            (GameObject, TextMeshProUGUI) PhotoButton(string name, int place, string says, Action clicked)
            {
                // Inactive until it's complete, so the copied text's translation scripts never start.
                var button = new GameObject(name);
                button.SetActive(false);
                button.layer = training.gameObject.layer;
                RectTransform area = button.AddComponent<RectTransform>();
                area.SetParent(buttons, false);
                area.anchorMin = training.anchorMin;
                area.anchorMax = training.anchorMax;
                area.sizeDelta = new Vector2(Width, oldSize.y - 2f * Shadow);
                area.anchoredPosition = new Vector2(oldAt.x + oldSize.x / 2f - Shadow - Width * (place + 0.5f), oldAt.y);
                button.AddComponent<Image>().color = Color.white; // the white edge

                var inner = new GameObject("Picture") { layer = button.layer };
                RectTransform innerArea = inner.AddComponent<RectTransform>();
                innerArea.SetParent(area, false);
                innerArea.sizeDelta = area.sizeDelta - new Vector2(2f * Edge, 2f * Edge);
                Image image = inner.AddComponent<Image>();
                // Its part of the same photo, without the edge.
                Rect whole = oldPhoto.textureRect;
                float high = whole.height * 0.855f, wide = high * innerArea.sizeDelta.x / innerArea.sizeDelta.y;
                image.sprite = Cut(oldPhoto, new Rect(whole.x + whole.width * 0.978f - wide * (place + 1), whole.y + (whole.height - high) / 2f, wide, high));

                GameObject text = Object.Instantiate(label.gameObject, area);
                foreach (string script in new[] { "TextLocaliserUI", "LocalisationFonts" })
                {
                    Component old = text.GetComponent(script);
                    if (old != null) Object.DestroyImmediate(old);
                }
                const float side = 0.0035f;
                RectTransform textArea = text.GetComponent<RectTransform>();
                textArea.sizeDelta = new Vector2((Width - 2f * side) * 1000f, oldLabelSize.y);
                textArea.anchoredPosition = new Vector2(0f, oldLabel.y);
                TextMeshProUGUI words = text.GetComponent<TextMeshProUGUI>();
                if (font != null) words.font = font;
                words.text = says;
                Shrink(words, size);
                words.raycastTarget = false;

                Button click = button.AddComponent<Button>();
                click.targetGraphic = image;
                if (example != null) click.colors = example.colors;
                click.onClick.AddListener((UnityAction)clicked);
                return (button, words);
            }
        }

        public static void Remove()
        {
            _undo?.Invoke();
            _undo = null;
        }

        /// <summary>Smaller when it doesn't fit on the photo.</summary>
        private static void Shrink(TextMeshProUGUI text, float most)
        {
            text.fontSizeMax = most;
            text.fontSizeMin = most * 0.45f;
            text.enableAutoSizing = true;
            text.enableWordWrapping = false;
        }

        private static Sprite Cut(Sprite from, Rect part) => Sprite.Create(from.texture, part, new Vector2(0.5f, 0.5f), from.pixelsPerUnit);

        /// <summary>The page with the big buttons is on the screen.</summary>
        public static bool FirstPageShown => _connect != null && GameAccess.IsShown(_connect.GetComponent<UIView>());

        /// <summary>As if the player clicked it. See <see cref="Lobby"/> for when that is possible.</summary>
        public static void Singleplayer()
        {
            if (_connect == null) throw new InvalidOperationException("the main menu is gone");
            _connect.SingleplayerButton();
        }
    }

    /// <summary>Singleplayer plays the custom map as long as the menu says that one is next; the other buttons always play the game's own maps.</summary>
    [HarmonyPatch]
    internal static class NormalButtons
    {
        [HarmonyPatch(typeof(ConnectToServer), nameof(ConnectToServer.SingleplayerButton)), HarmonyPrefix]
        private static bool Single()
        {
            try { MenuMaps.StopOpening(); return Lobby.Pressed(); }
            catch (Exception ex) { Core.Fail("The Singleplayer button: " + ex); return true; }
        }

        [HarmonyPatch(typeof(ConnectToServer), nameof(ConnectToServer.MultiplayerButton)), HarmonyPrefix]
        private static void Multi() { MenuMaps.StopOpening(); Lobby.Stop(); Core.SetPlaying(null); }

        [HarmonyPatch(typeof(ConnectToServer), nameof(ConnectToServer.TrainingButton)), HarmonyPrefix]
        private static void Training() { MenuMaps.StopOpening(); Lobby.Stop(); Core.SetPlaying(null); }
    }
}
