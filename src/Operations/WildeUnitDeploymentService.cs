using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Data;

namespace WildeHumanMod.Operations
{
    internal static class WildeUnitDeploymentService
    {
        private static readonly Dictionary<GameItem, (DeploymentRecord Record, DeploymentQuoteResult Quote)> prepared =
            new Dictionary<GameItem, (DeploymentRecord, DeploymentQuoteResult)>();

        internal static void Clear() => prepared.Clear();

        internal static bool PrepareNative(EmployeeContainerData employee, GameItem container, DeploymentQuoteResult quote)
        {
            prepared.Remove(container);
            var record = new DeploymentRecord { DeploymentId = NewId(), EmployeeId = employee.EmployeeId };
            if (!TryPrepare(employee, container, record)) return false;
            prepared[container] = (record, quote);
            return true;
        }

        internal static DeploymentQuoteResult PreparedQuote(GameItem container) =>
            container != null && prepared.TryGetValue(container, out var sale) ? sale.Quote : null;

        internal static bool Begin(EmployeeContainerData employee, GameItem container, bool native, out DeploymentRecord record)
        {
            if (native)
            {
                record = null;
                if (container == null || !prepared.TryGetValue(container, out var sale)) return false;
                prepared.Remove(container);
                record = sale.Record;
                return record.EmployeeId == employee.EmployeeId;
            }
            record = new DeploymentRecord { DeploymentId = NewId(), EmployeeId = employee.EmployeeId };
            return TryPrepare(employee, container, record);
        }

        internal static void Forget(GameItem container)
        {
            if (container != null) prepared.Remove(container);
        }

        internal static string NewId() => "dep_" + Guid.NewGuid().ToString("N");

        private static bool TryPrepare(EmployeeContainerData employee, GameItem container, DeploymentRecord record)
        {
            if (container == null || !WildeDispatchEconomy.CanDispatchFrom(employee, container)) return false;
            try
            {
                return ModEntry.UnitDispatchHooks?.Get(employee)?.TryPrepareDeparture(employee, container, record) == true &&
                    !string.IsNullOrEmpty(record.UnitDispatchPayload);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModId}] Departure snapshot failed: {ex.Message}");
                return false;
            }
        }

        internal static UnitDispatchNightDecision BeforeNight(EmployeeContainerData employee, DeploymentRecord record, int day)
        {
            if (!EmployeeUnitAvailability.IsNonBiological(employee)) return UnitDispatchNightDecision.Continue;
            var handler = ModEntry.UnitDispatchHooks?.Get(employee);
            if (handler == null || day <= 0 || record.LastUnitDispatchNight >= day)
                return UnitDispatchNightDecision.Defer;
            try
            {
                var decision = handler.BeforeNightlyDeploymentSettlement(employee, record, day);
                if (decision != UnitDispatchNightDecision.Defer)
                {
                    record.LastUnitDispatchNight = day;
                    WildeSaveRepository.MarkDirty();
                }
                return decision;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModId}] Before settlement failed: {ex.Message}");
                return UnitDispatchNightDecision.Defer;
            }
        }

        internal static void QueueReturn(WildeSaveState save, EmployeeContainerData employee, DeploymentRecord record)
        {
            if (!string.IsNullOrEmpty(record?.UnitDispatchPayload))
                save.PendingUnitDispatchReturns[employee.EmployeeId] = record;
            if (!save.PendingReturns.Contains(employee.EmployeeId)) save.PendingReturns.Add(employee.EmployeeId);
        }

        internal static void QueueEarlyReturn(WildeSaveState save, EmployeeContainerData employee, DeploymentRecord record)
        {
            record.CancelSettlementBonus = true;
            record.PendingByproducts?.Clear();
            employee.LastDeploymentFaction = record.BuyerFaction;
            employee.PendingReturnTip = 0;
            QueueReturn(save, employee, record);
        }

        internal static bool CompletePlacedReturn(WildeSaveState save, EmployeeContainerData employee, GameItem container)
        {
            if (container?.parentInventory == null || !save.PendingReturns.Remove(employee.EmployeeId)) return false;
            save.PendingUnitDispatchReturns.Remove(employee.EmployeeId);
            employee.IsDeployed = false;
            WildeSaveRepository.MarkDirty();
            return true;
        }
    }
}
