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
    /// The "Map Editor" button on the main menu board. It stands beside Training, as the user asked. The board has no
    /// free space there, so that photo is cut off on the right and the new button takes the space.
    /// </summary>
    internal static class MenuEntry
    {
        private const string Root = "---------- Systems ---------", Name = "MapMaker button";
        private const string Menu = "---------- UI -----------/UI Canvases/Wall Corkboard/Main Menu UI Canvas - DISABLE FOR BAKE/Main Menu";
        // In the board's own units; the game's photos have a shadow of this width around their white edge.
        private const float Width = 0.0572f, Shadow = 0.0023f, Edge = 0.0008f;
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

            Vector2 oldAt = training.anchoredPosition, oldSize = training.sizeDelta, oldLabel = label.anchoredPosition;
            Sprite oldPhoto = photo.sprite;

            // Inactive until it's complete, so the copied text's translation scripts never start.
            var button = new GameObject(Name);
            button.SetActive(false);
            button.layer = training.gameObject.layer;
            RectTransform area = button.AddComponent<RectTransform>();
            area.SetParent(buttons, false);
            area.anchorMin = training.anchorMin;
            area.anchorMax = training.anchorMax;
            area.sizeDelta = new Vector2(Width, oldSize.y - 2f * Shadow);
            area.anchoredPosition = new Vector2(oldAt.x + oldSize.x / 2f - Shadow - Width / 2f, oldAt.y);
            button.AddComponent<Image>().color = Color.white; // the white edge

            var inner = new GameObject("Picture") { layer = button.layer };
            RectTransform innerArea = inner.AddComponent<RectTransform>();
            innerArea.SetParent(area, false);
            innerArea.sizeDelta = area.sizeDelta - new Vector2(2f * Edge, 2f * Edge);
            Image image = inner.AddComponent<Image>();
            // The rest of the same photo, without its edge.
            Rect whole = oldPhoto.textureRect;
            float high = whole.height * 0.855f, wide = high * innerArea.sizeDelta.x / innerArea.sizeDelta.y;
            image.sprite = Cut(oldPhoto, new Rect(whole.x + whole.width * 0.978f - wide, whole.y + (whole.height - high) / 2f, wide, high));

            GameObject text = Object.Instantiate(label.gameObject, area);
            foreach (string script in new[] { "TextLocaliserUI", "LocalisationFonts" })
            {
                Component old = text.GetComponent(script);
                if (old != null) Object.DestroyImmediate(old);
            }
            RectTransform textArea = text.GetComponent<RectTransform>();
            textArea.sizeDelta = new Vector2(48f, label.sizeDelta.y);
            textArea.anchoredPosition = new Vector2(-Width / 2f + 0.004f + 0.024f, oldLabel.y);
            TextMeshProUGUI words = text.GetComponent<TextMeshProUGUI>();
            foreach (TMP_FontAsset font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if (font.name == "CaveatBrush-Regular") words.font = font;
            words.text = "Map Editor";
            words.fontSizeMax = words.fontSize; // a little smaller when it doesn't fit on the photo
            words.fontSizeMin = words.fontSize * 0.6f;
            words.enableAutoSizing = true;
            words.enableWordWrapping = false;
            words.raycastTarget = false;

            Button click = button.AddComponent<Button>();
            click.targetGraphic = image;
            Button example = buttons.Find("Multiplayer button")?.GetComponent<Button>();
            if (example != null) click.colors = example.colors;
            click.onClick.AddListener((UnityAction)World.EditorWorld.Open);

            // The Training photo now ends where the new button starts.
            float left = oldSize.x - Shadow - Width;
            Rect full = oldPhoto.textureRect;
            photo.sprite = Cut(oldPhoto, new Rect(full.x, full.y, full.width * left / oldSize.x, full.height));
            float moved = (oldSize.x - left) / 2f;
            training.sizeDelta = new Vector2(left, oldSize.y);
            training.anchoredPosition = oldAt - new Vector2(moved, 0f);
            label.anchoredPosition = oldLabel + new Vector2(moved, 0f);

            button.SetActive(true);
            _undo = () =>
            {
                if (button != null) Object.Destroy(button);
                if (training == null) return;
                photo.sprite = oldPhoto;
                training.sizeDelta = oldSize;
                training.anchoredPosition = oldAt;
                label.anchoredPosition = oldLabel;
            };
            _connect = connect;
            Core.Log("Added the Map Editor button to the main menu");
            return true;
        }

        public static void Remove()
        {
            _undo?.Invoke();
            _undo = null;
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
            try { return Lobby.Pressed(); }
            catch (Exception ex) { Core.Fail("The Singleplayer button: " + ex); return true; }
        }

        [HarmonyPatch(typeof(ConnectToServer), nameof(ConnectToServer.MultiplayerButton)), HarmonyPrefix]
        private static void Multi() { Lobby.Stop(); Core.SetPlaying(null); }

        [HarmonyPatch(typeof(ConnectToServer), nameof(ConnectToServer.TrainingButton)), HarmonyPrefix]
        private static void Training() { Lobby.Stop(); Core.SetPlaying(null); }
    }
}
