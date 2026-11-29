using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Chemistry
{
    internal static class EquipmentPowerLight
    {
        private enum State { Off, Low, Ready }

        // 灯心坐标以仪器原图左上角为原点；贴在物品的旋转节点下，随贴图翻转。
        private static readonly Dictionary<string, Vector2> LampCenters = new Dictionary<string, Vector2>
        {
            [ChemistryCatalog.ToolItemId("balance")] = new Vector2(8, 25.5f),
            [ChemistryCatalog.ToolItemId("ph_meter")] = new Vector2(8, 23.5f),
            [ChemistryCatalog.ToolItemId("conductivity_meter")] = new Vector2(10.5f, 22.5f),
            [ChemistryCatalog.ToolItemId("centrifuge")] = new Vector2(14, 25.5f),
            [ChemistryCatalog.ToolItemId("distiller")] = new Vector2(8, 24),
            [ChemistryCatalog.ToolItemId("hotplate_stirrer")] = new Vector2(9, 21),
            [ChemistryCatalog.ToolItemId("heating_mantle")] = new Vector2(10.5f, 22),
            [ChemistryCatalog.ToolItemId("fume_hood")] = new Vector2(8, 27),
            [ChemistryCatalog.ToolItemId("ultrasonic_cleaner")] = new Vector2(36, 21),
            [ChemistryCatalog.ToolItemId("drying_oven")] = new Vector2(33, 41),
            [ChemistryCatalog.ToolItemId("microscope")] = new Vector2(22, 24),
            [ChemistryCatalog.ToolItemId("spectrometer")] = new Vector2(9, 20),
            [ChemistryCatalog.ToolItemId("chromatograph")] = new Vector2(21, 22),
            [ChemistryCatalog.ToolItemId("rotary_evaporator")] = new Vector2(17, 42),
            [ChemistryCatalog.ToolItemId("freeze_dryer")] = new Vector2(28, 38),
            [ChemistryCatalog.ToolItemId("autoclave")] = new Vector2(18, 5),
            [ChemistryCatalog.ToolItemId("glovebox")] = new Vector2(55, 30)
        };
        private static readonly ConditionalWeakTable<GameItemElement, Lamp> Lamps =
            new ConditionalWeakTable<GameItemElement, Lamp>();

        internal static void Refresh(GameItemElement item)
        {
            if (item.identifier == null || !LampCenters.TryGetValue(item.identifier, out Vector2 center)) return;
            Image background = item.background?.image;
            if (background == null || background.sprite == null) return;
            if (!Lamps.TryGetValue(item, out Lamp lamp))
            {
                lamp = new Lamp(background, center);
                Lamps.Add(item, lamp);
            }
            State state = LabEquipmentPanel.TryGetBatteryStatus(item, out bool ready)
                ? (ready ? State.Ready : State.Low) : State.Off;
            lamp.Update(state, background.color.a, background.enabled);
        }

        internal static void Hide(GameItemElement item)
        {
            if (Lamps.TryGetValue(item, out Lamp lamp)) lamp.Hide();
        }

        [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.ToggleBackground))]
        private static class HideWithSprite
        {
            private static void Postfix(GameItemElement __instance, bool enabled)
            {
                if (!enabled) Hide(__instance);
            }
        }

        private sealed class Lamp
        {
            private readonly Image halo;
            private readonly Image rim;
            private readonly Image core;
            private readonly CanvasGroup visibility;
            private State? displayedState;

            internal Lamp(Image background, Vector2 center)
            {
                var node = new GameObject("Equipment Power Light", typeof(RectTransform), typeof(CanvasGroup));
                var rect = (RectTransform)node.transform;
                rect.SetParent(background.rectTransform, false);
                Vector2 size = background.sprite.rect.size;
                rect.anchorMin = rect.anchorMax = new Vector2(center.x / size.x, 1f - center.y / size.y);
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = Vector2.zero;
                visibility = node.GetComponent<CanvasGroup>();
                visibility.blocksRaycasts = false;
                halo = AddSquare(rect, 7f);
                rim = AddSquare(rect, 4.5f);
                core = AddSquare(rect, 2.5f);
            }

            internal void Update(State state, float opacity, bool visible)
            {
                if (visibility.gameObject.activeSelf != visible) visibility.gameObject.SetActive(visible);
                if (!visible) return;
                if (visibility.alpha != opacity) visibility.alpha = opacity;
                if (displayedState == state) return;
                displayedState = state;
                bool lit = state != State.Off;
                halo.enabled = lit;
                Color32 glow = state == State.Ready ? new Color32(96, 243, 135, 255) : new Color32(255, 162, 70, 255);
                halo.color = new Color32(glow.r, glow.g, glow.b, 55);
                rim.color = lit ? new Color32(glow.r, glow.g, glow.b, 190) : new Color32(31, 34, 36, 255);
                core.color = state switch
                {
                    State.Ready => new Color32(204, 255, 170, 255),
                    State.Low => new Color32(255, 224, 142, 255),
                    _ => new Color32(68, 73, 75, 255)
                };
            }

            internal void Hide()
            {
                if (visibility != null && visibility.gameObject.activeSelf)
                    visibility.gameObject.SetActive(false);
            }

            private static Image AddSquare(RectTransform parent, float size)
            {
                var node = new GameObject("Lamp pixel", typeof(RectTransform), typeof(Image));
                var rect = (RectTransform)node.transform;
                rect.SetParent(parent, false);
                rect.sizeDelta = new Vector2(size, size);
                Image image = node.GetComponent<Image>();
                image.raycastTarget = false;
                return image;
            }
        }
    }
}
