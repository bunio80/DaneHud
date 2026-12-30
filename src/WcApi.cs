using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Entity;

namespace DaneHud
{
    /// <summary>v79: minimalny klient API WeaponCore (kanał 67549756549) — tylko to, co potrzebne do poboru prądu broni.</summary>
    static class WcApi
    {
        const long Channel = 67549756549;
        static object session;                    // MySession, dla którego zarejestrowano handler
        static Func<MyDefinitionId, float> getMaxPower;
        static Func<MyEntity, bool> hasCoreWeapon;
        static readonly Dictionary<MyDefinitionId, float> maxCache = new Dictionary<MyDefinitionId, float>();

        public static bool Ready => hasCoreWeapon != null;

        /// <summary>Wołać przy każdym liczeniu; rejestruje się raz na sesję.</summary>
        public static void Ensure()
        {
            var s = Sandbox.Game.World.MySession.Static;
            if (s == null || MyAPIGateway.Utilities == null || ReferenceEquals(s, session)) return;
            session = s;
            getMaxPower = null; hasCoreWeapon = null; maxCache.Clear();
            try
            {
                MyAPIGateway.Utilities.RegisterMessageHandler(Channel, Handle);
                MyAPIGateway.Utilities.SendModMessage(Channel, "ApiEndpointRequest");
            }
            catch { }
        }

        static void Handle(object o)
        {
            if (o is string) return;
            var d = o as IReadOnlyDictionary<string, Delegate>;
            if (d == null) return;
            Delegate x;
            if (d.TryGetValue("GetMaxPower", out x)) getMaxPower = x as Func<MyDefinitionId, float>;
            if (d.TryGetValue("HasCoreWeaponBase", out x)) hasCoreWeapon = x as Func<MyEntity, bool>;
            maxCache.Clear();
        }

        public static bool IsWeapon(MyEntity e)
        {
            try { return hasCoreWeapon != null && hasCoreWeapon(e); } catch { return false; }
        }

        /// <summary>Maks. pobór broni w MW wg WeaponCore (MaxPower + IdlePower); 0 = brak danych.</summary>
        public static float MaxPower(MyDefinitionId id)
        {
            if (getMaxPower == null) return 0f;
            float v;
            if (maxCache.TryGetValue(id, out v)) return v;
            try { v = getMaxPower(id); } catch { v = 0f; }
            maxCache[id] = v;
            return v;
        }
    }
}
