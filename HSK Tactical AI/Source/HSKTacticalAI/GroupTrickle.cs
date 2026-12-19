using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// Reinforcement groups made one pawn at a time (performance review, 2026-12-19). Generating a pawn costs about 17 ms
    /// on the full HSK list, and a wave made in one go froze the game for up to 0.45 s. Who comes is still chosen at once by
    /// the game's own group maker (points, weights, our GroupFill); the pawns are then generated one every few ticks, and
    /// the group is handed over complete. A group whose reason to come has gone by then is dropped. Not saved: a game saved
    /// in the second or two in between simply has the wave called again.
    /// </summary>
    public static class GroupTrickle
    {
        private const int Every = 6;   // ticks between two pawns

        private class Order
        {
            public Map map;
            public PawnGroupMakerParms parms;
            public Queue<PawnGenOptionWithXenotype> todo;
            public readonly List<Pawn> done = new List<Pawn>();
            public Func<bool> wanted;
            public Action<List<Pawn>> deliver;
            public string what;
        }

        private static readonly List<Order> orders = new List<Order>();
        public static int Groups, Dropped;
        public static void ResetForGame() => orders.Clear();

        /// <summary>Choose the group now; deliver() gets its pawns when they are ready. False: nobody to send.</summary>
        public static bool Begin(Map map, PawnGroupMakerParms parms, int cap, Func<bool> wanted, Action<List<Pawn>> deliver, string what)
        {
            if (!PawnGroupMakerUtility.TryGetRandomPawnGroupMaker(parms, out PawnGroupMaker maker)) return false;
            var options = PawnGroupMakerUtility.ChoosePawnGenOptionsByPoints(parms.points, maker.options, parms).Take(cap).ToList();
            if (options.Count == 0) return false;
            orders.Add(new Order { map = map, parms = parms, todo = new Queue<PawnGenOptionWithXenotype>(options), wanted = wanted, deliver = deliver, what = what });
            return true;
        }

        public static void Tick(Map map)
        {
            if (orders.Count == 0 || Find.TickManager.TicksGame % Every != 0) return;
            Order o = null;
            foreach (Order x in orders) if (x.map == map) { o = x; break; }   // one pawn per map and turn, whatever is waiting
            if (o == null) return;
            try
            {
                if (!o.wanted()) { Drop(o); return; }
                if (o.todo.Count > 0)
                {
                    Pawn p = Make(o.todo.Dequeue(), o.parms);
                    if (p != null) o.done.Add(p);
                    if (o.todo.Count > 0) return;
                }
                orders.Remove(o);
                if (o.done.Count == 0) return;
                Groups++;
                o.deliver(o.done);
            }
            catch (Exception e) { TaiLog.Caught("GroupTrickle (" + o.what + ")", e); Drop(o); }
        }

        private static void Drop(Order o)
        {
            orders.Remove(o);
            Dropped++;
            foreach (Pawn p in o.done) if (!p.Spawned && !p.Destroyed && p.ParentHolder == null) Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.Discard);
        }

        /// <summary>As PawnGroupKindWorker_Normal makes a raider. One whose generation fails in some mod's code is left out.</summary>
        private static Pawn Make(PawnGenOptionWithXenotype o, PawnGroupMakerParms parms)
        {
            try
            {
                var r = new PawnGenerationRequest(o.Option.kind, parms.faction, PawnGenerationContext.NonPlayer, parms.tile, mustBeCapableOfViolence: true, inhabitant: parms.inhabitants, forcedXenotype: o.Xenotype);
                if (!Find.Storyteller.difficulty.ChildRaidersAllowed) r.AllowedDevelopmentalStages = DevelopmentalStage.Adult;
                return PawnGenerator.GeneratePawn(r);
            }
            catch (Exception e) { TaiLog.Caught("GroupTrickle.Make", e); return null; }
        }
    }

    /// <summary>Compiled getters for members of mods we only know by name: some 50 times faster than reflection.</summary>
    public static class FastGet
    {
        public static Func<object, T> Of<T>(Type type, string member)
        {
            MemberInfo m = (MemberInfo)AccessTools.Property(type, member) ?? AccessTools.Field(type, member);
            if (m == null) return null;
            ParameterExpression p = Expression.Parameter(typeof(object));
            Expression body = Expression.MakeMemberAccess(Expression.Convert(p, type), m);
            return Expression.Lambda<Func<object, T>>(body.Type == typeof(T) ? body : Expression.Convert(body, typeof(T)), p).Compile();
        }
    }
}
