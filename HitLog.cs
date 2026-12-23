// HitLog.cs - only for the log (WriteLog): what every attack that can not be guarded in the game did to you. Nothing is changed here.
//
//   HIT       the first hit of a series, and every hit with another outcome than the one before it: monster, attack, guarded or not
//   AFTER     three seconds later: how many hits, the stamina every half second, the actions of the hunter and of the monster
//   STUCK?    the hunter is held or does not come out of an action, or the monster does not go on, although the hit was guarded
//   RESULT    at the end of the quest: one line per attack that hit you
// The hooks only put what they saw into a queue; everything else runs with the updates.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SharpPluginLoader.Core.Entities;

namespace GuardEverything
{
    public partial class Plugin
    {
        // actions of a hunter or a monster: the number of the running one, and lists with their names
        private const int Actions = 0x61C8, ActionNow = 0xAC, ActionLists = 0x68, ActionName = 0x20;
        private const int MonsterKind = 0x12280, CaughtHunter = 0x1C340;        // the hunter a monster holds
        private const int HeldBy = 0xDDA0, HeldState = 0xDDB8;                  // the monster that holds the hunter, 1 = really held
        private const double FollowTime = 3, FollowMonsterTime = 12;

        private readonly record struct Hit(double At, AttackInfo Attack, long Monster, long Player, int Guard, float Health, float HealthAfter, float Stamina, float StaminaAfter, float Given, int Sharp, int SharpAfter, int GivenSharp);

        private readonly ConcurrentQueue<Hit> _hits = new();
        private readonly Dictionary<long, string> _names = new();       // loaded monster -> "Zinogre (em057)"
        private readonly List<Follow> _follows = new();
        private readonly Dictionary<string, Result> _results = new();
        private int _hitLines;
        private bool _logSeen;

        /// <summary>One attack of one monster, from its first hit until three seconds later (longer while the monster does not go on).</summary>
        private sealed class Follow
        {
            public AttackInfo Attack;
            public string Who;
            public long Player, Monster;
            public double From, LastHit, NextSample, HunterSince;
            public int Hits, Guarded, LastOutcome;
            public float Health, Stamina, Lowest, Given;
            public int Sharp, GivenSharp;
            public (int, int) Hunter, MonsterNow;
            public int MonsterActions;
            public readonly StringBuilder Samples = new(), HunterText = new(), MonsterText = new();
            public bool Written;
        }

        private sealed class Result { public int Guarded, Broken, NotGuarding, Stuck; public float LostGuarded, Given; public string Why; }

        /// <summary>From the hook, right after the game has handled the hit.</summary>
        private void NoteHit(in HitFacts h, int guard, float given, int givenSharp)
        {
            if (_hits.Count < 5000)
                _hits.Enqueue(new Hit(Now, h.Attack ?? h.Left, h.Monster, h.Player, guard, h.Health, Health(h.Player), h.Stamina, Stamina(h.Player), given, h.Sharp, SharpnessOf(h.Weapon), givenSharp));
        }

        private void ForgetHitLog()
        {
            _hits.Clear();
            _follows.Clear();
            _results.Clear();
            _leftInfo.Clear();
            _hitLines = 0;
        }

        private void StepHitLog(double now)
        {
            if (LogOn != _logSeen)
            {
                _logSeen = LogOn;
                if (_logSeen) ScanAgain();      // the names of the attacks are only read for the log
                else ForgetHitLog();
            }
            if (!LogOn) return;
            while (_hits.TryDequeue(out var hit)) AddHit(hit);
            for (int i = _follows.Count - 1; i >= 0; i--)
                if (StepFollow(_follows[i], now)) _follows.RemoveAt(i);
        }

        private static string Outcome(int guard) => guard switch
        {
            0 => "GUARDED (small push)", 1 => "GUARDED (middle push)", 2 => "GUARDED (large push)", NotAsked => "you were not guarding", _ => "THE GUARD DID NOT HOLD",
        };

        private void AddHit(in Hit hit)
        {
            string who = _names.TryGetValue(hit.Monster, out string name) ? name : SpeciesOf(hit.Attack.Path) ?? "something else";
            string key = $"{who}: {hit.Attack}";
            if (!_results.TryGetValue(key, out var r))
            {
                if (_results.Count >= 1000) return;
                _results[key] = r = new Result { Why = hit.Attack.Why };
            }
            bool guarded = hit.Guard is >= 0 and <= 2;
            if (guarded) { r.Guarded++; r.LostGuarded += Math.Max(0, hit.Health - hit.HealthAfter); r.Given += hit.Given; }
            else if (hit.Guard == NotAsked) r.NotGuarding++;
            else r.Broken++;

            int outcome = guarded ? 1 : hit.Guard == NotAsked ? 2 : 3;
            string text = $"{key}, knockback {hit.Attack.Kind}{(hit.Attack.IsPin ? " (pin, grab or pull)" : "")}: {Outcome(hit.Guard)}, health {F(hit.Health)} -> {F(hit.HealthAfter)}, " +
                          $"stamina {F(hit.Stamina)} -> {F(hit.StaminaAfter)}{(hit.Given > 0 ? $" ({F(hit.Given)} given back)" : "")}" +
                          (hit.Sharp < 0 ? "" : $", sharpness {hit.Sharp} -> {hit.SharpAfter}{(hit.GivenSharp > 0 ? $" ({hit.GivenSharp} given back)" : "")}");
            if (hit.Attack.Why != null)     // an attack that was not changed: a few lines are enough
            {
                if (r.Guarded + r.Broken + r.NotGuarding <= 3) HitLine($"HIT by an attack that stays unblockable ({hit.Attack.Why}): {text}");
                return;
            }
            var attack = hit.Attack;
            var f = _follows.Find(x => !x.Written && x.Attack == attack && x.Who == who);
            if (f == null || f.LastOutcome != outcome) HitLine($"HIT by a changed attack (guard type {Unblockable} in the game): {text}");
            if (f == null)
            {
                if (_follows.Count >= 40) { Count("hits that were not followed"); return; }
                f = new Follow
                {
                    Attack = attack, Who = who, Player = hit.Player, Monster = _names.ContainsKey(hit.Monster) ? hit.Monster : 0, From = hit.At, NextSample = hit.At + 0.5,
                    HunterSince = hit.At, Health = hit.Health, Stamina = hit.Stamina, Lowest = hit.StaminaAfter, Sharp = hit.Sharp, Hunter = (-1, -1), MonsterNow = (-1, -1),
                };
                _follows.Add(f);
            }
            f.Hits++;
            if (guarded) f.Guarded++;
            f.LastOutcome = outcome;
            f.LastHit = hit.At;
            f.Lowest = Math.Min(f.Lowest, hit.StaminaAfter);
            f.Given += hit.Given;
            f.GivenSharp += hit.GivenSharp;
        }

        private void HitLine(string text)
        {
            if (++_hitLines <= 1500) Write(text); else Count("hit lines over the limit");
        }

        /// <summary>True when nothing is left to see.</summary>
        private bool StepFollow(Follow f, double now)
        {
            if (f.Player != _player) { WriteAfter(f, now, "cut short, the hunter was loaded again"); return true; }
            if (f.Monster != 0 && !_names.ContainsKey(f.Monster)) f.Monster = 0;
            if (f.Monster != 0 && NewAction(f.Monster, ref f.MonsterNow, f.MonsterText)) f.MonsterActions++;
            if (!f.Written)
            {
                if (NewAction(f.Player, ref f.Hunter, f.HunterText)) f.HunterSince = now;
                float stamina = Stamina(f.Player);
                f.Lowest = Math.Min(f.Lowest, stamina);
                while (now >= f.NextSample && f.NextSample <= f.From + FollowTime + 0.01) { f.Samples.Append($" {F(stamina)}"); f.NextSample += 0.5; }
                if (now - f.From < FollowTime) return false;
                WriteAfter(f, now, null);
            }
            // the monster of a guarded hit has to go on
            if (f.Monster == 0 || f.Guarded == 0) return true;
            if (f.MonsterActions > 1)
            {
                if (f.Attack.IsPin) HitLine($"WENT ON {F(now - f.From)} s after the guarded pin: {f.Who}, {f.MonsterText}");
                return true;
            }
            if (now - f.From < FollowMonsterTime) return false;
            Stuck(f, $"the monster is still in the same action {F(now - f.From)} s after the hit ({f.MonsterText})");
            return true;
        }

        private void WriteAfter(Follow f, double now, string cut)
        {
            if (f.Written) return;
            f.Written = true;
            HitLine($"AFTER {F(now - f.From)} s{(cut == null ? "" : $" ({cut})")}: {f.Who}: {f.Attack}: hits {f.Hits}, guarded {f.Guarded}, health {F(f.Health)} -> {F(Health(f.Player))}, " +
                    $"stamina {F(f.Stamina)} ->{f.Samples} (every 0.5 s), lowest {F(f.Lowest)}, given back {F(f.Given)}, sharpness {f.Sharp} -> {SharpnessOf(Mem.Read<long>(f.Player + PlayerWeapon))}, given back {f.GivenSharp}, hunter: {f.HunterText}, monster: {(f.MonsterText.Length == 0 ? "?" : f.MonsterText)}");
            if (cut != null || f.Guarded == 0 || f.Guarded < f.Hits) return;
            if (HunterIsHeld(f.Player)) Stuck(f, $"the hunter is held ({f.HunterText})");
            else if (f.Monster != 0 && Mem.Read<long>(f.Monster + CaughtHunter) == f.Player) Stuck(f, "the monster thinks that it holds the hunter");
            else if (now - Math.Max(f.HunterSince, f.LastHit) > 2 && NameOfAction(f.Player, f.Hunter).Contains("DAMAGE")) Stuck(f, $"the hunter does not come out of {NameOfAction(f.Player, f.Hunter)}");
        }

        private void Stuck(Follow f, string what)
        {
            if (_results.TryGetValue($"{f.Who}: {f.Attack}", out var r)) r.Stuck++;
            HitLine($"STUCK? {f.Who}: {f.Attack}: {what}");
        }

        private void EndHitLog(string why)
        {
            if (LogOn)
            {
                while (_hits.TryDequeue(out var hit)) AddHit(hit);
                foreach (var f in _follows) WriteAfter(f, Now, "cut short, " + why);
                foreach (var (key, r) in _results.OrderBy(x => x.Value.Why != null).ThenBy(x => x.Key, StringComparer.Ordinal))
                    Write($"RESULT {key}: guarded {r.Guarded} (health lost {F(r.LostGuarded)}, stamina given back {F(r.Given)}), guard did not hold {r.Broken}, not guarding {r.NotGuarding}, stuck {r.Stuck}" +
                          (r.Why == null ? "" : $" - stays unblockable: {r.Why}"));
            }
            ForgetHitLog();
        }

        // =====================================================================
        // reading actions and names
        // =====================================================================
        private static bool HunterIsHeld(long player)
        {
            var a = ActionOf(player);
            return a is (1, 403) or (1, 405) or (1, 707) || Mem.Read<long>(player + HeldBy) != 0 && Mem.Read<int>(player + HeldState) == 1;
        }

        private static (int Set, int Id) ActionOf(long unit) => (Mem.Read<int>(unit + Actions + ActionNow), Mem.Read<int>(unit + Actions + ActionNow + 4));

        /// <summary>True when the action is another one than before; its name is then added to the text.</summary>
        private static bool NewAction(long unit, ref (int, int) last, StringBuilder text)
        {
            var now = ActionOf(unit);
            if (now == last) return false;
            last = now;
            if (text.Length < 600) text.Append(text.Length == 0 ? "" : " > ").Append(NameOfAction(unit, now));
            return true;
        }

        private static string NameOfAction(long unit, (int Set, int Id) a)
        {
            if (a.Set is >= 0 and < 4 && a.Id >= 0)
            {
                long list = unit + Actions + ActionLists + a.Set * 16;
                long actions = Mem.Read<long>(list);
                if (actions != 0 && a.Id < Mem.Read<int>(list + 8))
                {
                    string name = Mem.ReadText(Mem.Read<long>(Mem.Read<long>(actions + a.Id * 8L) + ActionName), 80);
                    if (!string.IsNullOrEmpty(name)) return $"{name.Substring(name.LastIndexOf(':') + 1)} {a.Set}:{a.Id}";
                }
            }
            return $"{a.Set}:{a.Id}";
        }

        private static string NameOf(long monster, string species) =>
            Mem.TryRead(monster + MonsterKind, out int kind) && kind is >= 0 and < 200 ? $"{(MonsterType)kind} ({species})" : species;
    }
}
