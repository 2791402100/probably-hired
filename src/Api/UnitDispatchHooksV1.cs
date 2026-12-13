using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Data;

namespace WildeHumanMod.Api
{
    public enum UnitDispatchNightDecision
    {
        Continue,
        ReturnEarly,
        Defer
    }

    public interface IUnitDispatchHooksV1
    {
        void Register(string ownerModId, IUnitDispatchHandlerV1 handler);
        void Unregister(string ownerModId, IUnitDispatchHandlerV1 handler);
    }

    public interface IUnitDispatchHandlerV1
    {
        bool CanDispatch(EmployeeContainerData unit, GameItem container);
        bool TryPrepareDeparture(EmployeeContainerData unit, GameItem container, DeploymentRecord deployment);
        UnitDispatchNightDecision BeforeNightlyDeploymentSettlement(EmployeeContainerData unit, DeploymentRecord deployment, int day);
        GameItem RestoreReturn(EmployeeContainerData unit, DeploymentRecord deployment);
    }

    public sealed class UnitDispatchHookRegistry : IUnitDispatchHooksV1
    {
        public const string ExposedServiceKey = "unit_dispatch_hooks_v1";
        private readonly Dictionary<string, IUnitDispatchHandlerV1> handlers =
            new Dictionary<string, IUnitDispatchHandlerV1>(StringComparer.OrdinalIgnoreCase);

        public void Register(string ownerModId, IUnitDispatchHandlerV1 handler)
        {
            if (!string.IsNullOrWhiteSpace(ownerModId) && handler != null) handlers[ownerModId] = handler;
        }

        public void Unregister(string ownerModId, IUnitDispatchHandlerV1 handler)
        {
            if (!string.IsNullOrEmpty(ownerModId) && handlers.TryGetValue(ownerModId, out var value) &&
                ReferenceEquals(value, handler)) handlers.Remove(ownerModId);
        }

        internal IUnitDispatchHandlerV1 Get(EmployeeContainerData unit) =>
            unit != null && !string.IsNullOrEmpty(unit.SourceModId) &&
            handlers.TryGetValue(unit.SourceModId, out var value) ? value : null;

        internal bool CanDispatch(EmployeeContainerData unit, GameItem container)
        {
            try { return Get(unit)?.CanDispatch(unit, container) == true; }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModId}] Dispatch admission failed: {ex.Message}");
                return false;
            }
        }
    }
}
