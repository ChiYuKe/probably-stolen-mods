using System;
using System.Collections.Generic;
using System.Linq;

namespace Chemistry
{
    internal sealed partial class LabEquipmentPanel
    {
        private string selectedRecoveryTarget;

        private static SampleDef DirectRecoverySample(GameItem item)
        {
            SampleDef sample = SampleTable.Find(item?.identifier);
            return sample != null && item.identifier == sample.DetectedId && sample.Batch != "09" ? sample : null;
        }

        private static string[] RecoveryTargets(SampleDef sample) => sample?.Components
            .Where(component => !LabRefining.IsAcidTarget(sample, component.Symbol)
                && ChemistryCatalog.FindElement(component.Symbol) != null)
            .Select(component => component.Symbol).ToArray() ?? Array.Empty<string>();

        private bool IsDirectRecovery(GameItem item) => equipment?.Key == "distiller"
            && DirectRecoverySample(item) != null;

        private void CycleRecoveryTarget()
        {
            string[] targets = RecoveryTargets(DirectRecoverySample(Input));
            if (targets.Length < 2 || running || Dragging) return;
            int index = Array.IndexOf(targets, selectedRecoveryTarget);
            selectedRecoveryTarget = targets[(index + 1) % targets.Length];
            result = null;
            Refresh();
        }

        private string TemperatureText()
        {
            bool vacuum = equipment.Key == "rotary_evaporator";
            int degrees = LabDistillationData.Temperature(level, vacuum);
            return (vacuum ? Loc.Pick("减压", "Vacuum") : Loc.Pick("常压", "Atmospheric")) + $" · {degrees} °C";
        }

        private string DistillationBlocker() => DistillationBlocker(Input, Receiver, level, selectedRecoveryTarget);

        private string DistillationBlocker(GameItem input, GameItem bottle, int recipeLevel, string recoveryTarget)
        {
            if (IsDirectRecovery(input) && DirectRecoverySample(input) is SampleDef sample)
            {
                string[] targets = RecoveryTargets(sample);
                if (targets.Length == 0)
                    return Loc.Pick("该样品的可回收成分需要酸浸；请在提炼反应台按配方装料。",
                        "This sample needs acid leaching. Load the recipe at the refining station.");
                if (!targets.Contains(recoveryTarget)) recoveryTarget = targets[0];
                var component = Array.Find(sample.Components, part => part.Symbol == recoveryTarget);
                int needed = LabRefining.SamplesPerProduct(component.Percent);
                int available = input?.identifier == sample.DetectedId ? input.unitCount : 0;
                return available >= needed ? null
                    : Loc.Pick($"需要已检测样品 ×{needed}；当前有 {available}。", $"Load {needed} analyzed samples; {available} available.");
            }
            if (AqueousReactions.CanRecoverWater(input)) return WaterRecoveryBlocker(input, bottle);
            string reason = LabDistillationData.Blocker(input.identifier, recipeLevel);
            if (reason != null) return reason;
            if (!IsPortableGlass(bottle) || bottle.unitCount != 1)
                return Loc.Pick("装入 1 个空玻璃试剂瓶", "Load one empty glass reagent bottle");
            var batch = LabDistillationData.Products(input.identifier, recipeLevel);
            return ReagentBottle.CapacityFor(bottle) < batch.Units
                ? Loc.Pick("接收瓶至少需要 ", "Receiver needs at least ") + Volume(batch.Units) : null;
        }

        private string DistillationPreview()
        {
            if (IsDirectRecovery(Input) && DirectRecoverySample(Input) is SampleDef sample)
            {
                string[] targets = RecoveryTargets(sample);
                if (!targets.Contains(selectedRecoveryTarget)) selectedRecoveryTarget = targets.FirstOrDefault();
                var component = Array.Find(sample.Components, part => part.Symbol == selectedRecoveryTarget);
                if (component.Symbol == null) return Loc.Pick("该样品没有可直接回收的成分", "No component can be recovered directly from this sample");
                int needed = LabRefining.SamplesPerProduct(component.Percent);
                return Loc.Pick($"样品 ×{needed} → {SampleTable.ElementName(component.Symbol)} ×1",
                    $"Sample ×{needed} → {SampleTable.ElementName(component.Symbol)} ×1");
            }
            if (AqueousReactions.CanRecoverWater(Input))
            {
                var recovery = PlanWaterRecovery(Input);
                return WaterRecoverySummary(recovery.Water, recovery.Solid);
            }
            var batch = LabDistillationData.Products(Input.identifier, level);
            string name = batch.Distillate == Water ? Loc.Pick("水", "Water") : LabMixtureData.Name(batch.Distillate);
            return name + " · " + Volume(batch.Units);
        }

        private static string DistillationPhase(float elapsed)
        {
            if (elapsed < 0.26f) return Loc.Pick("加热升温…", "Heating...");
            if (elapsed < 0.58f) return Loc.Pick("液体蒸发…", "Evaporating...");
            if (elapsed < 0.85f) return Loc.Pick("蒸气冷凝…", "Condensing...");
            return Loc.Pick("收集冷凝液…", "Collecting condensate...");
        }

        private string Distill(LabInventoryGrid grid, GameItem input)
        {
            if (IsDirectRecovery(input) && DirectRecoverySample(input) is SampleDef sample) return RecoverSample(grid, input, sample);
            if (AqueousReactions.CanRecoverWater(input)) return RecoverWater(grid, input);
            GameItem bottle = Receiver;
            var batch = LabDistillationData.Products(input.identifier, level);
            string summary = DistillationPreview();
            var products = new List<MachineBatch.Product>
            {
                new MachineBatch.Product(batch.Distillate, output, batch.Units, ReagentBottle.SizeOf(bottle))
            };
            if (batch.Residue != null)
            {
                products.Add(new MachineBatch.Product(batch.Residue, byproduct));
            }
            if (input.identifier == LabMixtureData.Brine)
            {
                products.Add(new MachineBatch.Product(ReagentBottle.GlassEmpties[LabMixtureData.SmallBottle], receiver));
                summary += "\n" + Loc.Pick("空原瓶退回接收槽", "Source bottle returned to receiver slot");
            }
            var inputs = new List<(GameItem, int)> { (input, 1), (bottle, 1) };
            return MachineBatch.TryCommitMeasured(grid, inputs, products.ToArray()) ? summary : Failed;
        }

        private string RecoverSample(LabInventoryGrid grid, GameItem input, SampleDef sample)
        {
            string[] targets = RecoveryTargets(sample);
            if (targets.Length == 0) return Failed;
            if (!targets.Contains(selectedRecoveryTarget)) selectedRecoveryTarget = targets[0];
            var component = Array.Find(sample.Components, part => part.Symbol == selectedRecoveryTarget);
            ElementDef element = ChemistryCatalog.FindElement(component.Symbol);
            int needed = LabRefining.SamplesPerProduct(component.Percent);
            var inputs = new List<(GameItem, int)>();
            if (element == null || !MachineBatch.AddInputs(inputs, feed, input.identifier, needed)
                || !MachineBatch.TryCommit(grid, inputs, (element.ItemId, output))) return Failed;
            LabRefining.NotifyRecovered(element);
            return Loc.Pick($"已消耗已检测样品 ×{needed}，回收 {SampleTable.ElementName(component.Symbol)} ×1。",
                $"Consumed {needed} analyzed samples and recovered {SampleTable.ElementName(component.Symbol)} ×1.");
        }

        private string WaterRecoveryBlocker(GameItem input, GameItem bottle)
        {
            if (ReagentBottle.SizeOf(input) == ReagentBottle.Bulk)
                return Loc.Pick("先从大液桶分装到试剂瓶", "Transfer some solution from the bulk drum to a reagent bottle first");
            if (AqueousReactions.NeedsPhaseCollection(AqueousReactions.Read(input, input.unitCount)))
                return Loc.Pick("请先收集气体或过滤沉淀", "Collect the gas or filter the sediment first");
            if (!IsPortableGlass(bottle) || bottle.unitCount != 1)
                return Loc.Pick("装入空玻璃瓶接回冷凝水", "Load an empty glass bottle for the condensate");
            return PlanWaterRecovery(input, bottle).Water > 0 ? null
                : Loc.Pick("只剩少量浓缩液，无法再分离一格水", "Only a little concentrate remains. There is not enough water for another portion.");
        }

        private (int Water, int Remaining, string Solid, int SolidUnits) PlanWaterRecovery(GameItem sample) =>
            PlanWaterRecovery(sample, Receiver);

        private static (int Water, int Remaining, string Solid, int SolidUnits) PlanWaterRecovery(GameItem sample,
            GameItem bottle) => AqueousReactions.PlanWaterRecovery(AqueousReactions.Read(sample, sample.unitCount), sample.unitCount,
                ReagentBottle.CapacityFor(bottle));

        private static string WaterRecoverySummary(int units, string solid) =>
            Loc.Pick("冷凝水 ", "Condensed water ") + Volume(units) + " · "
            + (solid == null ? Loc.Pick("留下浓缩液", "concentrate remains") : AqueousReactions.Name(solid));

        private string RecoverWater(LabInventoryGrid grid, GameItem input)
        {
            var recovery = PlanWaterRecovery(input);
            if (recovery.Water <= 0) return Failed;
            var inputs = new List<(GameItem, int)> { (input, input.unitCount), (Receiver, 1) };
            var products = new List<MachineBatch.Product>
            {
                new(Water, output, recovery.Water, ReagentBottle.SizeOf(Receiver))
            };
            if (recovery.Solid != null)
            {
                products.Add(new MachineBatch.Product(AqueousReactions.ItemId(recovery.Solid), byproduct, recovery.SolidUnits));
                products.Add(new MachineBatch.Product(ReagentBottle.ReturnedEmpty(input), receiver));
            }
            else
            {
                string composition = AqueousReactions.ConcentratedSample(AqueousReactions.Read(input, input.unitCount),
                    input.unitCount, recovery.Remaining);
                products.Add(new MachineBatch.Product(input.identifier, byproduct, recovery.Remaining, ReagentBottle.SizeOf(input), composition));
            }
            return MachineBatch.TryCommitMeasured(grid, inputs, products.ToArray())
                ? WaterRecoverySummary(recovery.Water, recovery.Solid) : Failed;
        }
    }
}
