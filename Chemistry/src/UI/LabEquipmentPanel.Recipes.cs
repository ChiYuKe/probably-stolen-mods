using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Chemistry
{
    internal sealed partial class LabEquipmentPanel
    {
        private enum RecipeCategory { All, Liquid, Solid, Gas, Reading, Other }

        private sealed class AutoRecipe
        {
            internal readonly GameItem Input;
            internal readonly GameItem Receiver;
            internal readonly GameItem Battery;
            internal readonly int Level;
            internal readonly string RecoveryTarget;
            internal readonly string Product;
            internal readonly string ProductId;
            internal readonly string Ingredients;
            internal readonly RecipeCategory Category;

            internal AutoRecipe(GameItem input, GameItem receiver, GameItem battery, int level,
                string recoveryTarget, string product, string productId, string ingredients, RecipeCategory category)
            {
                Input = input;
                Receiver = receiver;
                Battery = battery;
                Level = level;
                RecoveryTarget = recoveryTarget;
                Product = product;
                ProductId = productId;
                Ingredients = ingredients;
                Category = category;
            }
        }

        private sealed class RecipeTile
        {
            internal CustomUIElement Button;
            internal Image InputIcon;
            internal Image ReceiverIcon;
            internal Image ProductIcon;
            internal Image CategoryMark;
            internal TMP_Text FlowArrow;
            internal TMP_Text ProductFallback;
            internal TMP_Text Ingredients;
            internal AutoRecipe Recipe;
        }

        private static readonly RecipeCategory[] RecipeCategories =
        {
            RecipeCategory.All, RecipeCategory.Liquid, RecipeCategory.Solid,
            RecipeCategory.Gas, RecipeCategory.Reading, RecipeCategory.Other
        };
        private const int RecipeColumns = 3;
        private const int RecipeRows = 3;
        private const int RecipesPerPage = RecipeColumns * RecipeRows;
        private static int recipeBudgetFrame = -1;
        private static double recipeBudgetDeadline;
        private RecipeSection recipeSection;
        private readonly CustomUIElement[] recipeTabs = new CustomUIElement[RecipeCategories.Length];
        private readonly Image[] recipeTabHighlights = new Image[RecipeCategories.Length];
        private readonly RecipeTile[] recipeTiles = new RecipeTile[RecipesPerPage];
        private readonly Dictionary<string, Sprite> recipeIcons = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private CustomUIElement recipeStatus;
        private CustomUIElement recipePrevious;
        private CustomUIElement recipeNext;
        private IEnumerator<AutoRecipe> autoRecipeScan;
        private List<AutoRecipe>[] pendingRecipes;
        private List<AutoRecipe>[] shownRecipes;
        private RecipeCategory recipeCategory;
        private int? autoRecipeSignature;
        private int recipePage;
        private float nextAutoRecipeCheck;

        private RecipeSection BuildRecipeSection()
        {
            if (CustomUIManager.Instance == null) return null;

            RecipeSection section = null;
            try
            {
                section = new RecipeSection();
                CustomUIBuilder builder = CustomUIManager.Instance.BuildInto(section.Content, useMetaPrefabs: false);
                BuildRecipeGrid(builder);
                RenderAutoRecipes(LabInventoryGrid.OpenGrid);
                return recipeSection = section;
            }
            catch (Exception error)
            {
                ChemistryMod.Log?.Warning("建立仪器配方区失败：" + error);
                if (section != null) Destroy(section.handler.gameObject);
                return null;
            }
        }

        private sealed class RecipeSection : PixelElement, MachineryWidget
        {
            internal const int MinWidth = 246;
            private const int ContentWidth = 478;
            private const int ContentHeight = 316;
            public bool canResize => false;
            public bool fillWidth { get; set; } = true;
            public int widthPixels { get; private set; } = MinWidth;
            public int heightPixels => ContentHeight / 2 + 8;
            public TreeNodeRender handler { get; }
            public TreeNodeRender inner { get; }
            public RectTransform rectTransform => handler.rectTransform;
            internal RectTransform Content { get; }

            internal RecipeSection()
            {
                handler = TreeNodeRender.Instantiate(this, "Equipment Recipes");
                handler.image.enabled = false;
                inner = TreeNodeRender.Instantiate().SetParent(handler);
                MachineryStyle.SetSliced(inner, MachineryStyle.BevelFrame);
                inner.image.raycastTarget = false;
                Content = new GameObject("RecipeGrid", typeof(RectTransform), typeof(VerticalLayoutGroup))
                    .GetComponent<RectTransform>();
                Content.SetParent(inner.rectTransform, false);
                Content.anchorMin = Content.anchorMax = new Vector2(0.5f, 1f);
                Content.pivot = new Vector2(0.5f, 1f);
                Content.localScale = new Vector3(0.5f, 0.5f, 1f);
                Content.anchoredPosition = new Vector2(0f, -4f);
                Content.sizeDelta = new Vector2(ContentWidth, ContentHeight);
                var layout = Content.GetComponent<VerticalLayoutGroup>();
                layout.spacing = 5f;
                layout.childAlignment = TextAnchor.UpperCenter;
                layout.childControlWidth = layout.childControlHeight = true;
                layout.childForceExpandWidth = layout.childForceExpandHeight = false;
                Validate();
            }

            public void Validate() => MachineryStyle.Place(inner, 0, 0, widthPixels, heightPixels);
            public void ResizePixels(int width, int height)
            {
                widthPixels = WidthPixelsClamp(width);
                Validate();
            }
            public int WidthPixelsClamp(int width) => Math.Max(MinWidth, width);
            public int HeightPixelsClamp(int height) => heightPixels;
            public int XClamp(int x) => 0;
            public int YClamp(int y) => 0;
            public bool Attach(PixelElement element) => false;
            public bool Detach(PixelElement element) => false;
        }

        private void BuildRecipeGrid(CustomUIBuilder builder)
        {
            builder.BeginRow(5f, TextAnchor.MiddleLeft);
            foreach (RecipeCategory category in RecipeCategories)
            {
                int index = (int)category;
                CustomUIElement tab = LabUi.Button(builder, RecipeCategoryLabel(category),
                    () => ChangeRecipeCategory(category), 74f, 30f, true, null);
                recipeTabs[index] = tab;
                if (tab?.Rect != null)
                    recipeTabHighlights[index] = AddRecipeImage(tab.Rect, "SelectedTab", 37f, 26f, 58f, 2f);
            }
            builder.End();

            for (int row = 0; row < RecipeRows; row++)
            {
                builder.BeginRow(7f, TextAnchor.MiddleLeft);
                for (int col = 0; col < RecipeColumns; col++)
                {
                    var tile = new RecipeTile();
                    recipeTiles[row * RecipeColumns + col] = tile;
                    tile.Button = LabUi.Button(builder, " ", () => SelectAutoRecipe(tile.Recipe),
                        150f, 77f, true, " ");
                    if (tile.Button?.Rect == null) continue;
                    if (tile.Button.text != null)
                    {
                        tile.Button.text.margin = new Vector4(7f, 0f, 7f, 17f);
                        tile.Button.text.fontSize = 14f;
                        tile.Button.text.alignment = TextAlignmentOptions.Bottom;
                        tile.Button.text.overflowMode = TextOverflowModes.Ellipsis;
                        tile.Button.text.richText = false;
                    }
                    tile.CategoryMark = AddRecipeImage(tile.Button.Rect, "CategoryMark", 75f, 5f, 132f, 2f);
                    tile.InputIcon = AddRecipeImage(tile.Button.Rect, "InputIcon", 24f, 16f, 21f, 21f);
                    tile.ReceiverIcon = AddRecipeImage(tile.Button.Rect, "ReceiverIcon", 49f, 16f, 21f, 21f);
                    Image outputWell = AddRecipeImage(tile.Button.Rect, "OutputWell", 111f, 10f, 36f, 34f);
                    outputWell.color = new Color(0.05f, 0.05f, 0.08f, 0.65f);
                    tile.ProductIcon = AddRecipeImage(tile.Button.Rect, "ProductIcon", 111f, 12f, 30f, 30f);
                    tile.FlowArrow = AddRecipeTileText(tile, "FlowArrow", 75f, 16f, 20f, 20f, 14f, ChemUi.Dim);
                    tile.ProductFallback = AddRecipeTileText(tile, "ProductFallback", 111f, 12f, 34f, 30f, 11f, ChemUi.Accent);
                    tile.Ingredients = AddRecipeTileText(tile, "Ingredients", 75f, 60f, 134f, 14f, 10f, ChemUi.Dim);
                    if (tile.FlowArrow != null) tile.FlowArrow.text = "→";
                }
                builder.End();
            }

            builder.BeginRow(5f, TextAnchor.MiddleLeft);
            recipePrevious = LabUi.Button(builder, "‹", () => ChangeRecipePage(-1), 40f, 30f, false, Loc.Pick("上一页", "Previous page"));
            LabUi.Label(builder, " ", null, 12f, 378f, 34f, true, ChemUi.Accent, true, TextAlignmentOptions.Center);
            recipeStatus = builder.Last;
            recipeNext = LabUi.Button(builder, "›", () => ChangeRecipePage(1), 40f, 30f, false, Loc.Pick("下一页", "Next page"));
            builder.End();
        }

        private static void PlaceRecipeTilePart(RectTransform rect, RectTransform parent, float x, float top, float width, float height)
        {
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(x, -top);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static Image AddRecipeImage(RectTransform parent, string name, float x, float top, float width, float height)
        {
            var part = new GameObject(name, typeof(RectTransform), typeof(Image));
            Image image = part.GetComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            PlaceRecipeTilePart(image.rectTransform, parent, x, top, width, height);
            return image;
        }

        private static TMP_Text AddRecipeTileText(RecipeTile tile, string name, float x, float top,
            float width, float height, float size, Color color)
        {
            if (tile.Button.text?.font == null) return null;
            var part = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            TextMeshProUGUI label = part.GetComponent<TextMeshProUGUI>();
            label.font = tile.Button.text.font;
            label.fontSharedMaterial = tile.Button.text.fontSharedMaterial;
            label.fontSize = size;
            label.color = color;
            label.alignment = TextAlignmentOptions.Center;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.richText = false;
            label.raycastTarget = false;
            PlaceRecipeTilePart(label.rectTransform, tile.Button.Rect, x, top, width, height);
            return label;
        }

        private void RenderAutoRecipes(LabInventoryGrid grid)
        {
            if (shownRecipes?[(int)recipeCategory] == null) recipeCategory = RecipeCategory.All;
            foreach (RecipeCategory category in RecipeCategories)
            {
                int index = (int)category;
                CustomUIElement tab = recipeTabs[index];
                if (tab?.root == null) continue;
                int tabCount = shownRecipes?[index]?.Count ?? 0;
                tab.root.SetActive(category == RecipeCategory.All || tabCount > 0);
                if (!tab.root.activeSelf) continue;
                string label = RecipeCategoryLabel(category);
                tab.SetText(tabCount > 0 ? label + " " + (tabCount > 99 ? "99+" : tabCount.ToString()) : label);
                bool selected = category == recipeCategory;
                Color accent = RecipeCategoryColor(category);
                tab.SetTextColor(selected ? accent : ChemUi.Dim);
                if (recipeTabHighlights[index] is Image underline)
                {
                    underline.enabled = selected;
                    underline.color = accent;
                }
            }

            List<AutoRecipe> recipes = shownRecipes?[(int)recipeCategory];
            int count = recipes?.Count ?? 0;
            int lastPage = Math.Max(0, (count - 1) / RecipesPerPage);
            recipePage = Math.Min(recipePage, lastPage);
            recipeStatus?.SetText(count > 0
                ? Loc.Get("equipment_recipe_grid_page", "{0} 条配方 · {1}/{2} 页 · 点击格子运行", "{0} recipes · {1}/{2} · Click to run", count, recipePage + 1, lastPage + 1)
                : shownRecipes == null ? Loc.Pick("正在扫描储物格…", "Scanning storage…") : EmptyRecipeMessage(grid));
            recipePrevious?.SetInteractable(recipePage > 0);
            recipeNext?.SetInteractable(recipePage < lastPage);

            int startIndex = recipePage * RecipesPerPage;
            for (int i = 0; i < recipeTiles.Length; i++)
            {
                RecipeTile tile = recipeTiles[i];
                if (tile?.Button?.Rect == null) continue;
                int index = startIndex + i;
                AutoRecipe recipe = index < count ? recipes[index] : null;
                if (ReferenceEquals(tile.Recipe, recipe) && tile.Button.root.activeSelf == (recipe != null)) continue;
                tile.Recipe = recipe;
                tile.Button.root.SetActive(recipe != null);
                if (recipe == null) continue;

                tile.Button.SetText(recipe.Product);
                tile.Button.SetTooltip(recipe.Ingredients + " → " + recipe.Product + "\n"
                    + Loc.Pick("点击自动装料并运行", "Click to load and run"));
                if (tile.Ingredients != null) tile.Ingredients.text = recipe.Ingredients;
                SetRecipeImage(tile.InputIcon, GetRecipeIcon(recipe.Input?.identifier));
                SetRecipeImage(tile.ReceiverIcon, GetRecipeIcon(recipe.Receiver?.identifier));
                SetRecipeImage(tile.ProductIcon, GetRecipeIcon(recipe.ProductId));
                tile.CategoryMark.color = RecipeCategoryColor(recipe.Category);
                if (tile.FlowArrow != null) tile.FlowArrow.enabled = recipe.Input != null;
                if (tile.ProductFallback != null)
                {
                    tile.ProductFallback.enabled = !tile.ProductIcon.enabled;
                    tile.ProductFallback.text = RecipeCategoryLabel(recipe.Category);
                }
            }
        }

        private static void SetRecipeImage(Image image, Sprite sprite)
        {
            image.sprite = sprite;
            image.enabled = sprite != null;
        }

        private static Color RecipeCategoryColor(RecipeCategory category) => category switch
        {
            RecipeCategory.Liquid => new Color32(119, 196, 215, 255),
            RecipeCategory.Solid => new Color32(224, 186, 128, 255),
            RecipeCategory.Gas => new Color32(169, 210, 154, 255),
            RecipeCategory.Reading => new Color32(195, 168, 220, 255),
            _ => ChemUi.Accent
        };

        private void ChangeRecipeCategory(RecipeCategory category)
        {
            if (category == recipeCategory || !(LabInventoryGrid.OpenGrid is LabInventoryGrid grid)) return;
            recipeCategory = category;
            recipePage = 0;
            RenderAutoRecipes(grid);
        }

        private void ChangeRecipePage(int delta)
        {
            if (LabInventoryGrid.OpenGrid is LabInventoryGrid grid)
            {
                recipePage = Math.Max(0, recipePage + delta);
                RenderAutoRecipes(grid);
            }
        }

        private void RefreshAutoRecipes(bool force = false)
        {
            if (recipeSection == null) return;
            if (force)
            {
                ResetRecipeScan();
                return;
            }
            LabInventoryGrid grid = LabInventoryGrid.OpenGrid;
            if (grid == null) return;
            if (autoRecipeScan == null && Time.unscaledTime < nextAutoRecipeCheck) return;
            // 同一帧展开多台仪器也共用预算，未完成的扫描在后续帧继续。
            double now = Time.realtimeSinceStartupAsDouble;
            if (recipeBudgetFrame != Time.frameCount)
            {
                recipeBudgetFrame = Time.frameCount;
                recipeBudgetDeadline = now + 0.0015;
            }
            if (now >= recipeBudgetDeadline) return;
            try
            {
                if (autoRecipeScan == null)
                {
                    nextAutoRecipeCheck = Time.unscaledTime + 1f;
                    int signature = RecipeInventorySignature(grid);
                    if (signature == autoRecipeSignature) return;
                    autoRecipeSignature = signature;
                    pendingRecipes = new List<AutoRecipe>[RecipeCategories.Length];
                    pendingRecipes[(int)RecipeCategory.All] = new List<AutoRecipe>();
                    autoRecipeScan = DiscoverAutoRecipes(grid).GetEnumerator();
                }

                int steps = 0;
                while (steps++ < 256 && Time.realtimeSinceStartupAsDouble < recipeBudgetDeadline)
                {
                    if (!autoRecipeScan.MoveNext())
                    {
                        autoRecipeScan.Dispose();
                        autoRecipeScan = null;
                        shownRecipes = pendingRecipes;
                        pendingRecipes = null;
                        RenderAutoRecipes(grid);
                        return;
                    }
                    if (autoRecipeScan.Current is AutoRecipe recipe)
                    {
                        pendingRecipes[(int)RecipeCategory.All].Add(recipe);
                        (pendingRecipes[(int)recipe.Category] ??= new List<AutoRecipe>()).Add(recipe);
                    }
                }
            }
            catch (Exception error)
            {
                ChemistryMod.Log?.Warning("扫描仪器配方失败：" + error);
                ResetRecipeScan();
                nextAutoRecipeCheck = Time.unscaledTime + 5f;
            }
        }

        private void ResetRecipeScan()
        {
            autoRecipeScan?.Dispose();
            autoRecipeScan = null;
            pendingRecipes = null;
            autoRecipeSignature = null;
            nextAutoRecipeCheck = 0f;
        }

        private Sprite GetRecipeIcon(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (recipeIcons.TryGetValue(id, out Sprite sprite)) return sprite;
            sprite = ChemUi.ModSprite(LabUi.Resolve(id).SpriteKey);
            recipeIcons[id] = sprite;
            return sprite;
        }

        private static string RecipeCategoryLabel(RecipeCategory category) => category switch
        {
            RecipeCategory.Liquid => Loc.Pick("液体", "Liquids"),
            RecipeCategory.Solid => Loc.Pick("固体", "Solids"),
            RecipeCategory.Gas => Loc.Pick("气体", "Gases"),
            RecipeCategory.Reading => Loc.Pick("读数", "Readings"),
            RecipeCategory.Other => Loc.Pick("其他", "Other"),
            _ => Loc.Pick("全部", "All")
        };

        private RecipeCategory ClassifyRecipe(string productId)
        {
            if (Task is EquipmentTask.Settings or EquipmentTask.Weigh or EquipmentTask.Volume
                or EquipmentTask.Acidity or EquipmentTask.Conductivity
                or EquipmentTask.AnalyzeSolid or EquipmentTask.AnalyzeFluid or EquipmentTask.AnalyzeAny)
                return RecipeCategory.Reading;
            if (Task == EquipmentTask.GasCollect || ReagentBottle.IsGas(productId)) return RecipeCategory.Gas;
            if (ReagentBottle.IsLiquid(productId)) return RecipeCategory.Liquid;
            if (productId != null && !LabProcessData.IsPackedSolid(productId)) return RecipeCategory.Solid;
            return Task switch
            {
                EquipmentTask.Mix or EquipmentTask.Dispense or EquipmentTask.Filter or EquipmentTask.Clarify => RecipeCategory.Liquid,
                EquipmentTask.SolidCycle => RecipeCategory.Solid,
                _ => RecipeCategory.Other
            };
        }

        private string EmptyRecipeMessage(LabInventoryGrid grid)
        {
            if (running) return Loc.Pick("设备正在运行。完成后会重新扫描储物格。", "The instrument is running. Storage will be rescanned when it finishes.");
            if (output?.childItem != null || byproduct?.childItem != null)
                return Loc.Pick("先取出产物，再选择下一条配方。", "Collect the current output before choosing another recipe.");
            if (battery != null && battery.childItem == null
                && !grid.StoredItems.Any(item => item.IsTag("power_source_item")
                    && PowerHelper.CanDrawPowerSource(item, equipment.PowerKj)))
                return Loc.Pick("储物格里没有电量足够的电池。", "No charged battery in storage can run this instrument.");
            return Loc.Pick("储物格里没有满足当前仪器条件的原料和配套物品。", "No stored ingredients and required items currently match this instrument.");
        }

        private IEnumerable<AutoRecipe> DiscoverAutoRecipes(LabInventoryGrid grid)
        {
            if (running || (feed == null && Task != EquipmentTask.Settings) || machine?.parentInventory == null
                || !GeneralHelper.IsItemEffectivelyOwned(machine)
                || IndustrialFactory.UsesMachine(machine) || output?.childItem != null || byproduct?.childItem != null
                || Running || AcidStation.Running || LabRefining.Running)
                yield break;

            // Snapshot inventory references before yielding so moving items cannot invalidate an enumerator.
            GameItem[] items = (feed?.childItems.AsEnumerable() ?? Enumerable.Empty<GameItem>())
                .Concat(receiver?.childItems.AsEnumerable() ?? Enumerable.Empty<GameItem>())
                .Concat(grid.StoredItems).ToArray();
            GameItem power = battery?.childItem;
            GameItem loadedReceiver = Receiver;
            if (power != null && !PowerHelper.CanDrawPowerSource(power, equipment.PowerKj)) power = null;
            var inputs = new List<GameItem>();
            var receivers = new List<GameItem> { null };
            var inputKeys = new HashSet<(string, int, int, string)>();
            var receiverKeys = new HashSet<(string, int, int, string)>();
            foreach (GameItem item in items)
            {
                yield return null;
                if (item == null || item == machine || item.parentInventory == null || item.unitCount <= 0) continue;
                if (battery != null && power == null && item.IsTag("power_source_item")
                    && PowerHelper.CanDrawPowerSource(item, equipment.PowerKj))
                    power = item;
                if (feed != null && AcceptsInput(item) && inputKeys.Add(RecipeItemKey(item))) inputs.Add(item);
                if (receiver != null && (item == loadedReceiver || CanBeRecipeReceiver(item))
                    && receiverKeys.Add(RecipeItemKey(item))) receivers.Add(item);
            }
            if (battery != null && power == null) yield break;
            if (Task == EquipmentTask.Settings) inputs.Add(null);

            int maxLevel = equipment.Adjustable ? 3 : 1;
            foreach (GameItem input in inputs)
            {
                yield return null;
                SampleDef recovery = Task == EquipmentTask.Distill && IsDirectRecovery(input)
                    ? DirectRecoverySample(input) : null;
                string[] targets = recovery == null ? new string[] { null } : RecoveryTargets(recovery);
                int receiverCount = NeedsRecipeReceiver(input) ? receivers.Count : 1;
                for (int index = 0; index < receiverCount; index++)
                {
                    yield return null;
                    GameItem recipeReceiver = receivers[index];
                    if ((recipeReceiver != null && recipeReceiver == input)
                        || (power != null && (power == input || power == recipeReceiver))) continue;
                    foreach (string target in targets)
                    {
                        HashSet<string> products = null;
                        for (int recipeLevel = 1; recipeLevel <= maxLevel; recipeLevel++)
                        {
                            yield return null;
                            if (RecipeCombinationBlocker(input, recipeReceiver, recipeLevel, target) != null) continue;
                            string product = RecipeProduct(input, recipeReceiver, recipeLevel, target, out string productId);
                            if (maxLevel > 1 && !(products ??= new HashSet<string>()).Add(product)) continue;
                            string ingredients = input?.name ?? Loc.Pick("空设备", "Empty instrument");
                            if (recovery != null)
                            {
                                var component = Array.Find(recovery.Components, part => part.Symbol == target);
                                ingredients += " ×" + LabRefining.SamplesPerProduct(component.Percent);
                            }
                            if (recipeReceiver != null) ingredients += " + " + recipeReceiver.name;
                            yield return new AutoRecipe(input, recipeReceiver, power, recipeLevel, target, product,
                                productId, ingredients, ClassifyRecipe(productId));
                        }
                    }
                }
            }
        }

        private bool NeedsRecipeReceiver(GameItem input) => receiver != null && (Task switch
            {
                EquipmentTask.Mix => input?.identifier != LabMixtureData.Layers && input?.identifier != LabMixtureData.Settled,
                EquipmentTask.Dispense or EquipmentTask.SeparateLayers or EquipmentTask.Titrate
                    or EquipmentTask.GasCollect or EquipmentTask.FreezeDry => true,
                EquipmentTask.Distill => !IsDirectRecovery(input),
                EquipmentTask.Filter => LabAnalysisData.IsDye(input?.identifier),
                EquipmentTask.AnalyzeAny => IsOpticalLiquid(input?.identifier),
                EquipmentTask.AnalyzeFluid => input?.identifier == LabProcessData.OilTrace,
                EquipmentTask.Seal => !LabProcessData.IsPackedSolid(input?.identifier),
                _ => false
            });

        private bool CanBeRecipeReceiver(GameItem item)
        {
            if (item == null) return false;
            return Task switch
            {
                EquipmentTask.Mix => IsMixIngredient(item),
                EquipmentTask.Dispense => ReagentBottle.IsLiquidEmpty(item.identifier) || ReagentBottle.IsLiquid(item.identifier),
                EquipmentTask.Distill or EquipmentTask.SeparateLayers or EquipmentTask.FreezeDry
                    or EquipmentTask.Seal or EquipmentTask.AnalyzeFluid => IsPortableGlass(item),
                EquipmentTask.Filter => item.identifier == LabAnalysisData.Carbon,
                EquipmentTask.AnalyzeAny => item.identifier == Water,
                EquipmentTask.Titrate => item.identifier == LabAnalysisData.Titrant
                    && ReagentBottle.SizeOf(item) != ReagentBottle.Bulk,
                EquipmentTask.GasCollect => ReagentBottle.IsGasEmpty(item.identifier),
                _ => false
            };
        }

        private static (string, int, int, string) RecipeItemKey(GameItem item) =>
            (item.identifier, item.unitCount, ReagentBottle.SizeOf(item), ReagentBottle.SavedComposition(item));

        private string RecipeProduct(GameItem input, GameItem second, int recipeLevel, string target, out string productId)
        {
            productId = null;
            if (input == null) return Loc.Pick("设备状态读数", "instrument status reading");
            string id = input.identifier;
            if (Task is EquipmentTask.AnalyzeSolid or EquipmentTask.AnalyzeFluid or EquipmentTask.AnalyzeAny)
            {
                if (SampleTable.Find(id) is SampleDef sample && id != sample.DetectedId)
                    return RecipeProductName(ref productId, sample.DetectedId);
                if (Task == EquipmentTask.AnalyzeFluid && id == LabProcessData.OilTrace)
                    return RecipeProductName(ref productId, LabProcessData.PeakA) + " + " + RecipeProductName(ref productId, LabProcessData.PeakB);
                return Loc.Pick("检测读数 / 成分报告", "analysis reading / composition report");
            }

            switch (Task)
            {
                case EquipmentTask.Weigh: return Loc.Pick("质量读数", "mass reading");
                case EquipmentTask.Volume: return Loc.Pick("体积读数", "volume reading");
                case EquipmentTask.Dispense:
                    if (id == LabMixtureData.Brine)
                        return RecipeProductName(ref productId, LabProcessData.BrineAliquot);
                    return Loc.Pick("分装 ", "transfer ") + Volume(AmountToDispense(input, second, recipeLevel))
                        + Loc.Pick(" 至 ", " to ") + (second?.name ?? Loc.Pick("接收瓶", "receiver"));
                case EquipmentTask.Acidity: return Loc.Pick("酸碱读数", "acidity reading");
                case EquipmentTask.Conductivity: return Loc.Pick("电导读数", "conductivity reading");
                case EquipmentTask.Settings: return Loc.Pick("设备状态读数", "instrument status");
                case EquipmentTask.GlasswareCycle: return Loc.Pick("清洁器皿", "clean glassware");
                case EquipmentTask.WaterCycle: return Loc.Pick("加热水样", "heated water sample");
                case EquipmentTask.SolidCycle: return Loc.Pick("研磨样品", "ground sample");
                case EquipmentTask.Distill:
                    if (IsDirectRecovery(input))
                        return RecipeProductName(ref productId, ChemistryCatalog.ElementItemId(target));
                    if (AqueousReactions.CanRecoverWater(input))
                    {
                        var water = PlanWaterRecovery(input, second);
                        return RecipeProductName(ref productId, Water) + " ×" + water.Water
                            + (water.Solid == null ? "" : " + " + AqueousReactions.Name(water.Solid));
                    }
                    var distilled = LabDistillationData.Products(id, recipeLevel);
                    return RecipeProductName(ref productId, distilled.Distillate) + (distilled.Residue == null ? "" : " + " + RecipeProductName(ref productId, distilled.Residue));
                case EquipmentTask.Mix:
                    if (id == LabAnalysisData.Dye) return RecipeProductName(ref productId, LabProcessData.ExtractMixed);
                    if (id == LabMixtureData.Layers) return RecipeProductName(ref productId, LabMixtureData.Emulsion);
                    if (id == LabMixtureData.Settled) return RecipeProductName(ref productId, LabMixtureData.Suspension);
                    if (second?.identifier == LabDistillationData.Ethanol)
                        return RecipeProductName(ref productId, LabDistillationData.Feed);
                    if (id == LabMixtureData.Water && second?.identifier == LabMixtureData.Oil) return RecipeProductName(ref productId, LabMixtureData.Emulsion);
                    if (id == LabMixtureData.Water && second?.identifier == LabProcessData.CarbonDioxide) return RecipeProductName(ref productId, LabProcessData.MineralWater);
                    if (id == LabMixtureData.Water && second?.identifier == LabAnalysisData.Dye) return RecipeProductName(ref productId, LabAnalysisData.Dilute);
                    if (id == LabMixtureData.Water && second?.identifier == LabProcessData.OilTrace) return RecipeProductName(ref productId, LabProcessData.WashMixed);
                    if (id == LabMixtureData.Water && second?.identifier == LabMixtureData.Salt)
                    {
                        if (equipment.Key != "hotplate_stirrer") return RecipeProductName(ref productId, LabMixtureData.Brine);
                        return RecipeProductName(ref productId, second.unitCount > 1
                            ? recipeLevel == 3 ? LabProcessData.Concentrated : LabProcessData.Saturated
                            : LabMixtureData.Brine);
                    }
                    if (id == LabMixtureData.Water && second?.identifier == LabMixtureData.Chalk)
                        return RecipeProductName(ref productId, LabMixtureData.Suspension);
                    if (IsDissolvableSolid(second, input) || IsMergeableLiquid(second, input))
                        return Loc.Pick("混合液 / 反应产物", "mixture / reaction product");
                    return RecipeProductName(ref productId, LabMixtureData.Suspension);
                case EquipmentTask.Settle:
                    if (id == LabMixtureData.Emulsion) return RecipeProductName(ref productId, LabMixtureData.Layers);
                    if (id == LabMixtureData.Brine) return RecipeProductName(ref productId, LabMixtureData.Crystals);
                    if (id == LabProcessData.BrineAliquot) return RecipeProductName(ref productId, LabMixtureData.Crystals);
                    if (id == LabProcessData.ExtractMixed) return RecipeProductName(ref productId, LabProcessData.ExtractLayers);
                    if (id == LabProcessData.WashMixed) return RecipeProductName(ref productId, LabProcessData.WashLayers);
                    if (id == LabProcessData.Saturated || id == LabProcessData.Concentrated) return RecipeProductName(ref productId, LabProcessData.LoadedCrystals);
                    return RecipeProductName(ref productId, LabMixtureData.Settled);
                case EquipmentTask.SeparateLayers:
                    if (id == LabProcessData.ExtractLayers)
                        return RecipeProductName(ref productId, LabProcessData.WaterTrace) + " + " + RecipeProductName(ref productId, LabProcessData.OilTrace);
                    if (id == LabProcessData.WashLayers)
                        return RecipeProductName(ref productId, LabProcessData.WashWater) + " + " + RecipeProductName(ref productId, LabProcessData.WashOil);
                    return RecipeProductName(ref productId, Water) + " + " + RecipeProductName(ref productId, LabMixtureData.Oil);
                case EquipmentTask.Filter:
                case EquipmentTask.Clarify:
                    if (LabAnalysisData.IsDye(id)) return RecipeProductName(ref productId, LabAnalysisData.Treated);
                    if (LabRefining.FindIntermediate(id) is LabRefining.Intermediate intermediate)
                        return RecipeProductName(ref productId, LabRefining.IntermediateId(intermediate.Symbol, true));
                    if (id == LabProcessData.ExtractMixed) return RecipeProductName(ref productId, LabProcessData.ExtractLayers);
                    if (id == LabProcessData.WashMixed) return RecipeProductName(ref productId, LabProcessData.WashLayers);
                    if (id == LabProcessData.Saturated)
                        return RecipeProductName(ref productId, LabMixtureData.Brine) + " + " + RecipeProductName(ref productId, LabMixtureData.SaltCake);
                    if (HasProcessSediment(id) || LabMixtureData.HasSolids(id))
                        return RecipeProductName(ref productId, Water) + " + " + RecipeProductName(ref productId, id == LabMixtureData.Suspension
                            ? LabMixtureData.Cake : LabMixtureData.SaltCake);
                    if (CanCollectAqueous(input, AqueousReactions.Precipitate))
                        return Loc.Pick("澄清液 + 沉淀", "clear liquid + precipitate");
                    return Loc.Pick("滤液 + 残渣", "filtrate + residue");
                case EquipmentTask.Dry:
                    if (id == LabMixtureData.Cake) return RecipeProductName(ref productId, LabMixtureData.Chalk);
                    if (id == LabMixtureData.SaltCake) return RecipeProductName(ref productId, LabMixtureData.Salt);
                    return Loc.Pick("干燥样品", "dried sample");
                case EquipmentTask.Titrate:
                    var titration = LabTitration.Combine(LabTitration.Read(input, input.unitCount),
                        LabTitration.Read(second, recipeLevel), input.unitCount + recipeLevel);
                    return RecipeProductName(ref productId, titration.Id) + " · " + Loc.Pick("滴加 ", "add ") + Volume(recipeLevel);
                case EquipmentTask.GasCollect:
                    string gas = CollectableGas(input);
                    return RecipeProductName(ref productId, gas == null ? LabProcessData.CarbonDioxide : AqueousReactions.ItemId(gas));
                case EquipmentTask.FreezeDry:
                    bool salt = id == LabMixtureData.Crystals || id == LabProcessData.LoadedCrystals;
                    return RecipeProductName(ref productId, salt ? LabMixtureData.Salt : LabMixtureData.Chalk) + " + " + RecipeProductName(ref productId, Water);
                case EquipmentTask.Seal:
                    if (LabProcessData.IsPackedSolid(id))
                        return RecipeProductName(ref productId, id == LabProcessData.SealedSalt ? LabMixtureData.Salt : LabMixtureData.Chalk);
                    return RecipeProductName(ref productId, id == LabMixtureData.Salt ? LabProcessData.SealedSalt : LabProcessData.SealedChalk);
                default: return equipment.ActionLabel;
            }
        }

        private static string RecipeProductName(ref string productId, string id)
        {
            productId ??= id;
            return ProductName(id);
        }

        private static string ProductName(string id)
        {
            if (string.IsNullOrEmpty(id)) return Loc.Pick("处理结果", "processed result");
            if (ChemistryCatalog.FindElementByItemId(id) is ElementDef element)
                return Loc.Pick(element.NameZh, element.NameEn);
            if (ChemistryCatalog.FindCompoundByItemId(id) is CompoundDef compound)
                return Loc.Pick(compound.NameZh, compound.NameEn);
            if (SampleTable.Find(id) is SampleDef sample) return sample.DisplayName(id == sample.DetectedId);
            if (LabRefining.FindIntermediate(id) is LabRefining.Intermediate intermediate) return intermediate.Name;
            if (LabAnalysisData.IsKnown(id)) return LabAnalysisData.Name(id);
            if (LabMixtureData.IsKnown(id)) return LabMixtureData.Name(id);
            if (LabProcessData.IsKnown(id)) return LabProcessData.Name(id);
            return id;
        }

        private int RecipeInventorySignature(LabInventoryGrid grid)
        {
            var signature = new HashCode();
            signature.Add(running || Running || AcidStation.Running || LabRefining.Running);
            signature.Add(IndustrialFactory.UsesMachine(machine));
            foreach (GameItem item in grid.StoredItems.Concat(Areas().SelectMany(area => area.childItems)))
            {
                if (item == null) continue;
                signature.Add(item.uniqueId);
                signature.Add(item.parentInventory);
                signature.Add(item.identifier);
                signature.Add(item.unitCount);
                signature.Add(item.spritePath);
                signature.Add(ReagentBottle.SavedComposition(item));
                if (battery != null && item.IsTag("power_source_item"))
                    signature.Add(PowerHelper.CanDrawPowerSource(item, equipment.PowerKj));
            }
            return signature.ToHashCode();
        }

        private void SelectAutoRecipe(AutoRecipe recipe)
        {
            LabInventoryGrid grid = LabInventoryGrid.OpenGrid;
            if (recipe == null || grid == null || Dragging) return;
            if (running || Running || AcidStation.Running || LabRefining.Running
                || !IsRecipeItemAvailable(grid, feed, recipe.Input)
                || !IsRecipeItemAvailable(grid, receiver, recipe.Receiver)
                || !IsRecipeItemAvailable(grid, battery, recipe.Battery))
            {
                RefreshAutoRecipes(force: true);
                return;
            }
            string blocker = BlockerFor(recipe.Input, recipe.Receiver, recipe.Battery, recipe.Level, recipe.RecoveryTarget);
            if (blocker != null)
            {
                result = blocker;
                resultLoad = CurrentLoad;
                Refresh();
                RefreshAutoRecipes(force: true);
                return;
            }

            if (!MoveRecipeItem(grid, feed, recipe.Input)
                || (receiver != null && !MoveRecipeItem(grid, receiver, recipe.Receiver))
                || (battery != null && !MoveRecipeItem(grid, battery, recipe.Battery)))
            {
                result = Loc.Pick("自动装料失败，请检查储物格空间和设备槽位。", "Could not load the recipe. Check storage space and instrument slots.");
                resultLoad = CurrentLoad;
                Refresh();
                return;
            }

            level = recipe.Level;
            selectedRecoveryTarget = recipe.RecoveryTarget;
            if (!grid.TrySaveMachineBatch())
            {
                result = Loc.Pick("配方已装入，但库存状态未能保存。", "Recipe loaded, but the inventory state could not be saved.");
                resultLoad = CurrentLoad;
                Refresh();
                return;
            }
            blocker = Blocker();
            if (blocker != null)
            {
                result = blocker;
                resultLoad = CurrentLoad;
                Refresh();
                RefreshAutoRecipes(force: true);
                return;
            }
            StartRun();
            RefreshAutoRecipes(force: true);
        }

        private static bool IsRecipeItemAvailable(LabInventoryGrid grid, GameInventory destination, GameItem item) =>
            item == null || (item.parentInventory != null && item.unitCount > 0
                && (item.parentInventory == destination || grid.IsStoredItem(item)));

        private bool MoveRecipeItem(LabInventoryGrid grid, GameInventory destination, GameItem selected)
        {
            if (destination == null) return selected == null;
            foreach (GameItem loaded in destination.childItems.ToArray())
            {
                if (loaded == selected) continue;
                if (GraphUtils.TryAcceptAll(grid.StorageInventoryArea, loaded) != 0) return false;
            }
            if (selected == null) return destination.childItems.Count == 0;
            if (selected.parentInventory == destination) return true;
            if (!grid.IsStoredItem(selected)) return false;
            return GraphUtils.TryAcceptAll(destination, selected) == 0 && selected.parentInventory == destination;
        }
    }
}
