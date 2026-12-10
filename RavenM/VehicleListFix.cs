using HarmonyLib;
using System.Collections.Generic;

namespace RavenM
{
    // Fork fix (Gate C run 1): RavenM revives remote vehicles with Vehicle.Ressurect, which registers the vehicle with
    // ActorManager again although it may still be registered. Die removes only one entry, so a destroyed vehicle stayed
    // in ActorManager.vehicles and the game threw in UpdateVehicleInteractions/VehicleParticleManager every frame
    // (19k exceptions on the guest in one match, which also makes the guest slow).
    [HarmonyPatch(typeof(ActorManager), nameof(ActorManager.RegisterVehicle))]
    public class VehicleRegisterOncePatch
    {
        static bool Prefix(Vehicle vehicle)
        {
            if (!IngameNetManager.instance.IsClient || ActorManager.instance == null) return true;
            return !ActorManager.instance.vehicles.Contains(vehicle);
        }
    }

    [HarmonyPatch(typeof(ActorManager), "UpdateVehicleInteractions")]
    public class VehiclePrunePatch
    {
        static readonly List<Vehicle> gone = new List<Vehicle>();

        static void Prefix(ActorManager __instance)
        {
            if (!IngameNetManager.instance.IsClient) return;
            var list = __instance.vehicles;
            for (int i = 0; i < list.Count; i++) if (list[i] == null) gone.Add(list[i]);   // Unity null: destroyed
            if (gone.Count == 0) return;
            foreach (var v in gone)
            {
                try { ActorManager.DropVehicle(v); } catch { list.Remove(v); }
                Plugin.logger.LogWarning("Removed a destroyed vehicle from the game's vehicle list");
            }
            gone.Clear();
        }
    }
}
