using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Chemistry
{
    internal static class EquipmentPowerLight
    {
        // 灯心坐标以仪器原图左上角为原点。直接点亮贴图里的像素，沿用游戏的绘制坐标。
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
        private static readonly Dictionary<(Sprite Source, bool Ready), Sprite> LitSprites =
            new Dictionary<(Sprite, bool), Sprite>();
        private static readonly ConditionalWeakTable<GameItemElement, AppliedLight> Lights =
            new ConditionalWeakTable<GameItemElement, AppliedLight>();

        private sealed class AppliedLight
        {
            internal Sprite Sprite;
        }

        internal static void Refresh(GameItemElement item)
        {
            if (item.identifier == null || !LampCenters.TryGetValue(item.identifier, out Vector2 center)) return;
            Image background = item.background?.image;
            if (background == null || !background.enabled || background.sprite == null
                || !LabEquipmentPanel.TryGetBatteryStatus(item, out bool ready))
            {
                Hide(item);
                return;
            }

            Sprite source = background.sprite;
            Lights.TryGetValue(item, out AppliedLight light);
            if (background.overrideSprite != source && background.overrideSprite != light?.Sprite) return;
            var key = (source, ready);
            if (!LitSprites.TryGetValue(key, out Sprite sprite))
            {
                sprite = CreateLitSprite(source, center, ready);
                LitSprites.Add(key, sprite);
            }
            if (sprite == null)
            {
                Hide(item);
                return;
            }
            if (background.overrideSprite != sprite) background.overrideSprite = sprite;
            light ??= Lights.GetValue(item, _ => new AppliedLight());
            light.Sprite = sprite;
        }

        internal static void Hide(GameItemElement item)
        {
            if (!Lights.TryGetValue(item, out AppliedLight light)) return;
            Image background = item.background?.image;
            if (background != null && background.overrideSprite == light.Sprite)
                background.overrideSprite = null;
            light.Sprite = null;
        }

        [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.ToggleBackground))]
        private static class HideWithSprite
        {
            private static void Postfix(GameItemElement __instance, bool enabled)
            {
                if (!enabled) Hide(__instance);
            }
        }

        private static Sprite CreateLitSprite(Sprite source, Vector2 center, bool ready)
        {
            Texture2D texture = source.texture;
            if (texture == null || !texture.isReadable || source.rect.width != texture.width
                || source.rect.height != texture.height) return null;

            int width = texture.width;
            int height = texture.height;
            int lampX = Mathf.FloorToInt(center.x);
            int lampY = height - 1 - Mathf.FloorToInt(center.y);
            const int GlowRadius = 4;
            Color32 tint = ready ? new Color32(122, 250, 153, 255) : new Color32(255, 172, 83, 255);
            Color32 core = ready ? new Color32(215, 255, 195, 255) : new Color32(255, 234, 162, 255);
            Color32[] pixels = texture.GetPixels32();
            for (int y = Mathf.Max(0, lampY - GlowRadius); y <= Mathf.Min(height - 1, lampY + GlowRadius); y++)
            for (int x = Mathf.Max(0, lampX - GlowRadius); x <= Mathf.Min(width - 1, lampX + GlowRadius); x++)
            {
                int index = y * width + x;
                Color32 original = pixels[index];
                if (original.a == 0) continue;
                int dx = x - lampX;
                int dy = y - lampY;
                int distanceSquared = dx * dx + dy * dy;
                float falloff = 1f - distanceSquared / (float)(GlowRadius * GlowRadius);
                if (falloff <= 0f) continue;
                Color32 lit = distanceSquared == 0 ? core
                    : Color32.Lerp(original, tint, 0.76f * falloff * falloff);
                lit.a = original.a;
                pixels[index] = lit;
            }

            var litTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = texture.name + (ready ? "_power_ready" : "_power_low"),
                filterMode = texture.filterMode,
                wrapMode = texture.wrapMode
            };
            litTexture.SetPixels32(pixels);
            // 物品命中检测会读取纹理透明度。
            litTexture.Apply();
            Vector2 pivot = new Vector2(source.pivot.x / width, source.pivot.y / height);
            return Sprite.Create(litTexture, source.rect, pivot, source.pixelsPerUnit, 0, SpriteMeshType.Tight, source.border);
        }
    }
}
