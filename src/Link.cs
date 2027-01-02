using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.GameSystems;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Entity;
using VRage.Game.ModAPI;

namespace DaneHud
{
    /// <summary>
    /// v33.2: z innego grida korzystamy tylko wtedy, gdy pozwoliłby na to terminal gry: siedzisz w nim (albo jest z nim
    /// połączony konektorem), stoisz przy nim albo masz do niego połączenie antenowe. Serwer stosuje tę samą zasadę
    /// (MyReplicableRightsValidator), więc bez połączenia i tak odrzuciłby każdą prośbę.
    /// </summary>
    internal partial class Ctx
    {
        /// <summary>Odległość od grida, przy której serwer przyjmuje prośby bez anteny (jak ALLOWED_PHYSICAL_DISTANCE w grze).</summary>
        static readonly double TouchMeters = MyConstants.DEFAULT_INTERACTIVE_DISTANCE * 3;

        static DateTime linkScan;
        static object linkSession;
        static readonly HashSet<MyCubeGrid> linkGrids = new HashSet<MyCubeGrid>();                 // gridy z anteną, której możesz użyć
        static readonly HashSet<MyDataBroadcaster> linkTmp = new HashSet<MyDataBroadcaster>();

        /// <summary>Jak lista gridów w terminalu (MyAntennaSystem.GetConnectedGridsInfo): połączenie w obie strony, także przez przekaźniki.</summary>
        static void ScanLinks(MyCharacter who, long identity)
        {
            var s = MySession.Static;
            if (ReferenceEquals(s, linkSession) && (DateTime.UtcNow - linkScan).TotalSeconds < 1) return;
            linkSession = s;
            linkScan = DateTime.UtcNow;
            linkGrids.Clear();
            linkTmp.Clear();
            var ants = MyAntennaSystem.Static;
            if (ants == null) return;
            ants.GetAllRelayedBroadcasters(who, identity, true, linkTmp, true);
            foreach (var b in linkTmp)
                if (b != null && !b.Closed && b.Entity is MyCubeBlock cb && cb.CubeGrid != null && b.CanBeUsedByPlayer(identity)) linkGrids.Add(cb.CubeGrid);
            linkTmp.Clear();
        }

        /// <summary>Czy masz połączenie z gridem: siedzisz w nim, stoisz przy nim albo łączy Was antena.</summary>
        static bool Connected(MyCubeGrid g)
        {
            var me = MySession.Static?.LocalCharacter;
            long identity = MySession.Static?.LocalPlayerId ?? 0;
            if (g == null || g.Closed || me == null || identity == 0) return false;
            try
            {
                ScanLinks(me, identity);
                var seat = me.GetTopMostParent() as MyCubeGrid;
                var pos = me.PositionComp.GetPosition();
                Func<MyCubeGrid, bool> ok = x => x != null && (ReferenceEquals(x, seat) || linkGrids.Contains(x) || x.PositionComp.WorldAABB.Distance(pos) <= TouchMeters);
                var group = MyCubeGridGroups.Static?.Logical.GetGroup(g);
                if (group == null) return ok(g);
                foreach (var n in group.Nodes) if (ok(n.NodeData)) return true;
                return false;
            }
            catch (Exception e) { Plugin.LogOnce("link", e); return false; }
        }

        /// <summary>
        /// Blok, który naprawdę jest Twój albo Ci udostępniony. Silniki, lampy i podwozia nie mają właściciela (brak IDModule),
        /// a gra uznaje je za dostępne dla każdego, więc same nie mogą dawać wglądu w cudzy grid.
        /// </summary>
        static bool OwnBlock(MyCubeBlock b, long who) => b?.IDModule != null && b is Sandbox.ModAPI.IMyTerminalBlock tb && SafeAccess(tb, who);

        static bool SafeAccess(Sandbox.ModAPI.IMyTerminalBlock tb, long who)
        {
            try { return tb.HasPlayerAccess(who); } catch { return false; }
        }

        /// <summary>Czy wolno pokazać dane tego grida i na nim działać: jest połączenie i choć jeden Twój (udostępniony) blok.</summary>
        internal static bool CanUse(IMyCubeGrid grid)
        {
            long who = MyAPIGateway.Session?.Player?.IdentityId ?? 0;
            if (!(grid is MyCubeGrid g) || who == 0 || !Connected(g)) return false;
            var group = new List<IMyCubeGrid>();
            try { MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group); } catch { }
            if (group.Count == 0) group.Add(grid);
            return group.OfType<MyCubeGrid>().Any(x => x.GetFatBlocks().Any(b => OwnBlock(b, who)));
        }

        /// <summary>Usuwa bloki, do których nie masz dostępu w terminalu.</summary>
        internal void KeepAccessible()
        {
            long who = MyAPIGateway.Session?.Player?.IdentityId ?? 0;
            Blocks.RemoveAll(b => b is Sandbox.ModAPI.IMyTerminalBlock tb && !SafeAccess(tb, who));
            BlockIds.Clear();
            foreach (var b in Blocks) BlockIds.Add(b.EntityId);
        }

        /// <summary>Tekst zamiast danych grida. Ten sam, gdy grida nie ma w pobliżu, żeby nie zdradzać, że cudzy grid tu jest.</summary>
        internal static string NoLink => L.T("brak połączenia antenowego", "no antenna link");
    }
}
