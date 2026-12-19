using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// AI Lab: the same raid and the same colonists in every variant of an A/B (2026-12-17). With a fixed seed the raid
    /// already has the same faction and the same pawn kinds, but its gear, traits and skills came out different between
    /// game launches (force score 674 vs 577 for one seed). Config `raidRecord` names a file: if it does not exist, the
    /// pawns are written to it; if it does, they are rebuilt from it - traits, skills and passions, weapon (stuff,
    /// quality, CE ammo loaded), apparel, inventory. Matched by position in the list and pawn kind; a pawn whose kind
    /// differs is left as generated (counted in the note). Health (old injuries, implants) is not replayed.
    /// </summary>
    public static class LabRaidRecord
    {
        /// <summary>Record the pawns to `path`, or rebuild them from it. Returns a note for the results.</summary>
        public static string RecordOrReplay(string path, List<Pawn> pawns, string tag)
        {
            try
            {
                if (!File.Exists(path)) { File.WriteAllLines(path, Record(pawns)); return tag + "Record=written(" + pawns.Count + ")"; }
                var lines = File.ReadAllLines(path).ToList();
                int ok = 0, skipped = 0;
                int i = -1;
                Pawn cur = null;
                bool use = false;
                foreach (string line in lines)
                {
                    string[] f = line.Split('|');
                    if (f[0] == "P")
                    {
                        i++;
                        cur = i < pawns.Count ? pawns[i] : null;
                        use = cur != null && cur.kindDef?.defName == f[1];
                        if (use) { Clear(cur); ok++; } else skipped++;
                        continue;
                    }
                    if (!use || cur == null) continue;
                    try { Apply(cur, f); } catch (Exception e) { TaiLog.Caught("LabRaidRecord.Apply " + f[0], e); }
                }
                return tag + "Record=replayed(" + ok + " of " + pawns.Count + (skipped > 0 ? ", " + skipped + " kind mismatch" : "") + ")";
            }
            catch (Exception e) { return tag + "Record=fail:" + e.GetType().Name; }
        }

        private static IEnumerable<string> Record(List<Pawn> pawns)
        {
            foreach (Pawn p in pawns)
            {
                yield return "P|" + p.kindDef?.defName;
                if (p.story?.traits != null)
                    foreach (Trait t in p.story.traits.allTraits) yield return "T|" + t.def.defName + "|" + t.Degree;
                if (p.skills != null)
                    foreach (SkillRecord s in p.skills.skills) yield return "S|" + s.def.defName + "|" + s.Level + "|" + (int)s.passion;
                ThingWithComps eq = p.equipment?.Primary;
                if (eq != null)
                {
                    yield return "E|" + Item(eq);
                    var (ammo, count) = Loaded(eq);
                    if (ammo != null) yield return "M|" + ammo.defName + "|" + count;
                }
                if (p.apparel != null) foreach (Apparel a in p.apparel.WornApparel) yield return "A|" + Item(a);
                if (p.inventory != null)
                    foreach (Thing t in p.inventory.innerContainer)
                        if (!(t is MinifiedThing)) yield return "I|" + Item(t);   // packed crew guns are the planner's, not the generator's
                // health (2026-12-17: without it the replayed raid's force score still differed by 10 %): old injuries,
                // missing parts, implants - def, body part (def and index among parts of that def), severity
                if (p.health?.hediffSet != null)
                    foreach (Hediff h in p.health.hediffSet.hediffs)
                        yield return "H|" + h.def.defName + "|" + (h.Part?.def.defName ?? "") + "|" + PartIndex(p, h.Part) + "|"
                                     + h.Severity.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        private static int PartIndex(Pawn p, BodyPartRecord part)
        {
            if (part == null) return 0;
            int i = 0;
            foreach (BodyPartRecord r in p.RaceProps.body.AllParts)
            {
                if (r == part) return i;
                if (r.def == part.def) i++;
            }
            return 0;
        }

        private static BodyPartRecord PartAt(Pawn p, string defName, int index)
        {
            if (string.IsNullOrEmpty(defName)) return null;
            int i = 0;
            foreach (BodyPartRecord r in p.RaceProps.body.AllParts)
            {
                if (r.def.defName != defName) continue;
                if (i == index) return r;
                i++;
            }
            return null;
        }

        private static string Item(Thing t)
        {
            t.TryGetQuality(out QualityCategory q);
            return t.def.defName + "|" + (t.Stuff?.defName ?? "") + "|" + (int)q + "|" + t.stackCount + "|" + t.HitPoints;
        }

        private static Thing Make(string[] f)
        {
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(f[1]);
            if (def == null) return null;
            ThingDef stuff = string.IsNullOrEmpty(f[2]) ? null : DefDatabase<ThingDef>.GetNamedSilentFail(f[2]);
            Thing t = ThingMaker.MakeThing(def, def.MadeFromStuff ? (stuff ?? GenStuff.DefaultStuffFor(def)) : null);
            t.TryGetComp<CompQuality>()?.SetQuality((QualityCategory)int.Parse(f[3]), ArtGenerationContext.Outsider);
            t.stackCount = Math.Max(1, Math.Min(int.Parse(f[4]), def.stackLimit));
            if (def.useHitPoints) t.HitPoints = Math.Max(1, Math.Min(int.Parse(f[5]), t.MaxHitPoints));
            return t;
        }

        private static void Clear(Pawn p)
        {
            p.equipment?.DestroyAllEquipment();
            p.apparel?.DestroyAll();
            // packed crew guns stay: the planner handed them out (CrewWeapons.Plan) when the raid spawned, and its gun teams
            // hold them - destroyed here, the re-plan reused a destroyed gun and threw (ab052 replay runs)
            if (p.inventory != null)
                foreach (Thing t in p.inventory.innerContainer.ToList())
                    if (!(t is MinifiedThing)) { p.inventory.innerContainer.Remove(t); t.Destroy(); }
            if (p.health?.hediffSet != null)
                foreach (Hediff h in p.health.hediffSet.hediffs.ToList())
                    if (h.def.isBad || h is Hediff_AddedPart || h is Hediff_Implant || h is Hediff_MissingPart) p.health.RemoveHediff(h);
            if (p.story?.traits != null)
                foreach (Trait t in p.story.traits.allTraits.ToList())
                    if (t.sourceGene == null) p.story.traits.RemoveTrait(t);
        }

        private static void Apply(Pawn p, string[] f)
        {
            switch (f[0])
            {
                case "T":
                    TraitDef td = DefDatabase<TraitDef>.GetNamedSilentFail(f[1]);
                    if (td != null && !p.story.traits.HasTrait(td)) p.story.traits.GainTrait(new Trait(td, int.Parse(f[2])));
                    break;
                case "S":
                    SkillDef sd = DefDatabase<SkillDef>.GetNamedSilentFail(f[1]);
                    var sk = sd != null ? p.skills?.GetSkill(sd) : null;
                    if (sk != null) { sk.Level = int.Parse(f[2]); sk.xpSinceLastLevel = 0f; sk.passion = (Passion)int.Parse(f[3]); }
                    break;
                case "E":
                    if (Make(f) is ThingWithComps eq && p.equipment != null) p.equipment.AddEquipment(eq);
                    break;
                case "M":
                    SetLoaded(p.equipment?.Primary, DefDatabase<ThingDef>.GetNamedSilentFail(f[1]), int.Parse(f[2]));
                    break;
                case "A":
                    if (Make(f) is Apparel a && p.apparel != null && a.def.apparel.PawnCanWear(p)) p.apparel.Wear(a, false, true);
                    break;
                case "I":
                    Thing it = Make(f);
                    if (it != null && !(it is MinifiedThing)) p.inventory?.innerContainer.TryAdd(it);   // a bare minified thing (old record): skip
                    break;
                case "N":
                    Thing inner = Make(f);
                    if (inner != null && inner.def.Minifiable) p.inventory?.innerContainer.TryAdd(inner.MakeMinified());
                    break;
                case "H":
                    HediffDef hd = DefDatabase<HediffDef>.GetNamedSilentFail(f[1]);
                    if (hd == null || p.health == null) break;
                    if (!(hd.isBad || typeof(Hediff_AddedPart).IsAssignableFrom(hd.hediffClass) || typeof(Hediff_Implant).IsAssignableFrom(hd.hediffClass)
                          || typeof(Hediff_MissingPart).IsAssignableFrom(hd.hediffClass))) break;   // only what Clear removed
                    BodyPartRecord part = PartAt(p, f[2], int.Parse(f[3]));
                    if (!string.IsNullOrEmpty(f[2]) && (part == null || p.health.hediffSet.PartIsMissing(part))) break;
                    Hediff h = HediffMaker.MakeHediff(hd, p, part);
                    h.Severity = float.Parse(f[4], System.Globalization.CultureInfo.InvariantCulture);
                    p.health.AddHediff(h, part);
                    break;
            }
        }

        // ---------------- CE magazine (reflection; CE stays optional) ----------------

        private static ThingComp AmmoComp(ThingWithComps eq) => eq?.AllComps.FirstOrDefault(c => c.GetType().Name == "CompAmmoUser");

        private static (ThingDef, int) Loaded(ThingWithComps eq)
        {
            ThingComp c = AmmoComp(eq);
            if (c == null) return (null, 0);
            var ammo = c.GetType().GetProperty("CurrentAmmo")?.GetValue(c) as ThingDef;
            object n = c.GetType().GetProperty("CurMagCount")?.GetValue(c);
            return (ammo, n is int k ? k : 0);
        }

        private static void SetLoaded(ThingWithComps eq, ThingDef ammo, int count)
        {
            ThingComp c = AmmoComp(eq);
            if (c == null || ammo == null) return;
            var t = c.GetType();
            t.GetProperty("SelectedAmmo")?.SetValue(c, ammo);
            MethodInfo reset = t.GetMethod("ResetAmmoCount", BindingFlags.Public | BindingFlags.Instance);
            if (reset != null)
            {
                var ps = reset.GetParameters();
                reset.Invoke(c, ps.Length == 1 ? new object[] { ammo } : new object[0]);
            }
            var cur = t.GetProperty("CurMagCount");
            if (cur != null && cur.CanWrite) cur.SetValue(c, count);
        }
    }
}
