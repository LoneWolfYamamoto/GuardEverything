// Hits.cs - what happened to a hit on the hunter: was it guarded? If an "always hits" attack was guarded, the event that would end
// the worn mantle is taken back. If a changed attack was guarded again and again, the stamina and the sharpness it took too much
// are given back. If you were not guarding, a forced end (Shells.cs) works as in the game.
//
// Two of the game's functions are watched: the one that handles a hit on the hunter, and the guard check it calls. Both always
// run as in the game. Only one bit, the stamina and the sharpness are changed afterwards, and only what this very hit did to them.
using System;
using System.Collections.Concurrent;
using System.Threading;
using SharpPluginLoader.Core.Memory;

namespace GuardEverything
{
    public partial class Plugin
    {
        private const string PlayerHitStart = "48 89 54 24 10 55 56 57 48 8D AC 24 70 FE FF FF 48 81 EC 90 02 00 00 48 8B F9 48 8B F2 48 8B 49 60 E8 ?? ?? ?? ?? 84 C0 0F 85";
        private const string GuardCheckStart =
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 56 48 83 EC 20 48 8B D9 49 8B F9 48 8B 49 60 49 8B E8 48 8B F2 " +
            "48 8B 81 B0 76 00 00 48 85 C0 0F 84";

        private const int DamageOwner = 0x60, HitAttacker = 0x08, HitNode = 0x38, NodeAttack = 0xA8, ShellOwner = 0xB40;
        private const int UnitState = 0x0C, UnitFlags = 0x60, ShellUnit = 0x400, ShellSettings = 0x288;
        // the player's events: one bit each, in two lists. The one that ends a mantle is bit 6 of these words
        private const int PlayerEvents = 0x8954, PlayerEvents2 = 0x8984, MantleBit = 6;
        private const int PlayerHealth = 0x7630, HealthNow = 0x64, PlayerStamina = 0x7638, StaminaNow = 0x6C;
        private const int PlayerWeapon = 0x76B0, Sharpness = 0x20F8;
        private const int PlayerGuard = 0x894C, Guarding = 0x18, NoGuard = 0x04;       // the game only asks its guard check with these bits
        private const int PlayerTools = 0x14F8, ToolTimers = 0xEFC, ToolCount = 20;
        private const int NotAsked = int.MinValue;

        private delegate nint PlayerHitDelegate(nint damage, nint hit);
        private delegate nint GuardCheckDelegate(nint damage, nint hit, nint context, nint table);
        private PlayerHitDelegate _playerHitDetour;      // kept: the hooks only hold pointers to them
        private GuardCheckDelegate _guardCheckDetour;
        private Hook<PlayerHitDelegate> _playerHitHook;
        private Hook<GuardCheckDelegate> _guardCheckHook;

        private string StartHits()
        {
            long post = _at["mantle event"] + 0x0F;
            if (!Mem.TryRead(post, out int jump) || post + 4 + jump != _at["event store"]) return "the game's mantle event is not as expected";
            string bad = HookProblem("the player hit function", _at["player hit"], PlayerHitStart) ?? HookProblem("the guard check", _at["guard check"], GuardCheckStart);
            if (bad != null) return bad;
            // the inner one first: alone it does nothing
            _guardCheckDetour = OnGuardCheck;
            _guardCheckHook = Hook.Create(_at["guard check"], _guardCheckDetour);
            _playerHitDetour = OnPlayerHit;
            _playerHitHook = Hook.Create(_at["player hit"], _playerHitDetour);
            return null;
        }

        private void StopHooks()
        {
            _playerHitHook?.Dispose();
            _guardCheckHook?.Dispose();
            WaitForHooks();
        }

        private struct HitFacts
        {
            public long Player, Shell;          // Shell = the "always hits" shell of this hit, or 0
            public AttackInfo Attack;           // set when the attack is one that was changed
            public AttackInfo Left;             // only for the log: an unblockable attack that was not changed
            public long Monster;                // only for the log
            public uint Events, Events2;
            public int OwnKind;                 // you are not guarding: the shell's own kind, for the time of this hit. 0 = nothing to do
            public long StaminaAt, Weapon;
            public float Health, Stamina, Mantle;
            public int Sharp;
        }

        // the hit this thread is handling: only its own guard check counts
        [ThreadStatic] private static int t_depth;
        [ThreadStatic] private static bool t_ask;
        [ThreadStatic] private static nint t_damage, t_hit;
        [ThreadStatic] private static int t_guard;

        private nint OnPlayerHit(nint damage, nint hit)
        {
            Interlocked.Increment(ref _inHooks);
            try
            {
                var hook = _playerHitHook ?? WaitFor(ref _playerHitHook);
                if (hook == null) return 0;
                HitFacts h = default;
                bool ask = false, lent = false;
                if (++t_depth == 1)
                {
                    try { ask = Active && _guardUp && ReadHit(damage, hit, ref h); }
                    catch (Exception e) { Error("before a hit", e); }
                    if (ask) { t_damage = damage; t_hit = hit; t_guard = NotAsked; }
                    t_ask = ask;
                }
                nint result;
                int guard;
                try
                {
                    if (ask && h.OwnKind != 0) lent = LendOwnKind(h.Shell, h.OwnKind);
                    result = hook.Original(damage, hit);
                }
                finally
                {
                    if (lent) EndOwnKind(h.Shell, h.OwnKind);
                    guard = t_guard;
                    if (--t_depth == 0) t_ask = false;
                }
                if (ask)
                {
                    try { AfterHit(h, guard); }
                    catch (Exception e) { Error("after a hit", e); }
                }
                return result;
            }
            finally { Interlocked.Decrement(ref _inHooks); }
        }

        private nint OnGuardCheck(nint damage, nint hit, nint context, nint table)
        {
            Interlocked.Increment(ref _inHooks);
            try
            {
                var hook = _guardCheckHook ?? WaitFor(ref _guardCheckHook);
                if (hook == null) return unchecked((nint)0xFFFFFFFFL);       // the game's "not guarded"
                nint result = hook.Original(damage, hit, context, table);
                if (t_ask && t_damage == damage && t_hit == hit) t_guard = unchecked((int)(long)result);
                return result;
            }
            finally { Interlocked.Decrement(ref _inHooks); }
        }

        /// <summary>True when the hit is on you and by a changed attack or an "always hits" shell (with the log on also by any other unblockable attack).</summary>
        private bool ReadHit(long damage, long hit, ref HitFacts h)
        {
            long player = Volatile.Read(ref _player);
            if (player == 0 || Mem.Read<long>(damage + DamageOwner) != player) return false;
            // The attack in the monster's list, through the volume that hit. The hit's own attack is only a copy made for this one hit.
            long node = Mem.Read<long>(hit + HitNode), attack = node == 0 ? 0 : Mem.Read<long>(node + NodeAttack), attacker = Mem.Read<long>(hit + HitAttacker);
            _attackInfo.TryGetValue(attack, out h.Attack);
            h.Monster = attacker;
            if (attacker != 0 && (Mem.Read<byte>(attacker + UnitState) & 0x0E) != 0 && (Mem.Read<uint>(attacker + UnitFlags) & ShellUnit) != 0)
            {
                long shell = Mem.Read<long>(attacker + ShellSettings);
                if (LogOn) h.Monster = Mem.Read<long>(attacker + ShellOwner);
                if (IsAlwaysHits(shell) && Mem.TryRead(player + PlayerEvents, out h.Events) && Mem.TryRead(player + PlayerEvents2, out h.Events2)) h.Shell = shell;
                if (h.Shell != 0 && _ownShells.TryGetValue(shell, out int own) && !IsGuarding(player)) h.OwnKind = own;
            }
            if (LogOn && h.Attack == null) h.Left = LeftAttack(attack);
            if (h.Attack == null && h.Shell == 0 && h.Left == null) return false;
            h.Player = player;
            h.StaminaAt = Mem.Read<long>(player + PlayerStamina);
            h.Stamina = Mem.Read<float>(h.StaminaAt + StaminaNow);
            h.Weapon = Mem.Read<long>(player + PlayerWeapon);
            h.Sharp = SharpnessOf(h.Weapon);
            if (LogOn) { h.Health = Health(player); h.Mantle = MantleTime(player); }
            return true;
        }

        private static bool IsGuarding(long player)
        {
            uint state = Mem.Read<uint>(player + PlayerGuard);
            return (state & Guarding) != 0 && (state & NoGuard) == 0;
        }

        /// <summary>For the log: the attack is unblockable and was not changed.</summary>
        private AttackInfo LeftAttack(long attack)
        {
            if (attack == 0 || !Mem.TryRead(attack + AttackGuard, out uint guard) || guard != Unblockable) return null;
            if (_leftInfo.TryGetValue(attack, out var info)) return info;
            return new AttackInfo { Path = "(not in a file of a monster that is here)", Index = Mem.Read<int>(attack + AttackIndex), Kind = Mem.Read<uint>(attack + AttackKnockback), Why = "not known here" };
        }

        private bool IsAlwaysHits(long shell) => shell != 0 && Mem.TryRead(shell + ShellKind, out int kind) && kind == AlwaysHits && IsAt(shell, ShellClass);

        private void AfterHit(in HitFacts h, int guard)
        {
            bool guarded = guard is >= 0 and <= 2;
            float given = 0;
            int givenSharp = 0;
            if (h.Attack != null)
            {
                if (guarded) Interlocked.Increment(ref _guarded); else Interlocked.Increment(ref _notGuarded);
                if (guarded && Active)
                {
                    given = GiveStaminaBack(h);
                    givenSharp = GiveSharpnessBack(h);
                }
            }
            if (LogOn && (h.Attack ?? h.Left) != null) NoteHit(h, guard, given, givenSharp);
            if (h.Shell == 0 || !guarded || !_config.KeepMantle || !Active || !IsAlwaysHits(h.Shell)) return;
            if (!_ownShells.ContainsKey(h.Shell) && (Mem.Read<uint>(h.Shell + ResourceUses) == 0 || SpeciesOf(PathAt(h.Shell)) == null)) return;
            const uint bit = 1u << MantleBit;
            bool one = (h.Events & bit) == 0 && (Mem.Read<uint>(h.Player + PlayerEvents) & bit) != 0;
            bool two = (h.Events2 & bit) == 0 && (Mem.Read<uint>(h.Player + PlayerEvents2) & bit) != 0;
            if (!one && !two) return;       // this hit did not post the event
            bool done = (!one || Mem.TryClearBit(h.Player + PlayerEvents, MantleBit)) & (!two || Mem.TryClearBit(h.Player + PlayerEvents2, MantleBit));
            Count(done ? "mantle events taken back" : "mantle events that could not be taken back");
            if (done && LogOn && h.Mantle > 0 && _mantleChecks.Count < 100) _mantleChecks.Enqueue((Now + 0.5, h.Player, h.Mantle));
        }

        // =====================================================================
        // Stamina and sharpness. The game takes them for every guarded hit. Attacks that nobody was meant to guard were never tuned for
        // that: some hit the hunter in every frame and would empty the stamina in a second, which breaks the guard. So the hits of
        // changed attacks within half a second cost together only as much as the most expensive one of them.
        // =====================================================================
        private const double CostTime = 0.5;
        private readonly object _costLock = new();
        private sealed class Paid { public double From = double.MinValue; public float Cost; }
        private readonly Paid _paidStamina = new(), _paidSharpness = new();

        /// <summary>What a guarded hit costs less, when this much was already paid in the running half second. Starts a new one when it is over.</summary>
        private float TooMuch(Paid paid, double now, float cost)
        {
            lock (_costLock)
            {
                if (now - paid.From >= CostTime || now < paid.From)
                {
                    paid.From = now;
                    paid.Cost = cost;
                    return 0;
                }
                float back = Math.Min(cost, paid.Cost);
                paid.Cost = Math.Max(paid.Cost, cost);
                return back;
            }
        }

        private float GiveStaminaBack(in HitFacts h)
        {
            if (!Mem.TryRead(h.StaminaAt + StaminaNow, out float after) || Mem.Read<long>(h.Player + PlayerStamina) != h.StaminaAt) return 0;
            float cost = h.Stamina - after;
            if (!(cost > 0) || !float.IsFinite(cost)) return 0;
            float back = TooMuch(_paidStamina, Now, cost);
            if (back <= 0) return 0;
            if (Mem.TryWrite(h.StaminaAt + StaminaNow, after + back)) return back;
            Count("stamina that could not be given back");
            return 0;
        }

        private int GiveSharpnessBack(in HitFacts h)
        {
            if (h.Sharp <= 0 || Mem.Read<long>(h.Player + PlayerWeapon) != h.Weapon) return 0;
            int after = SharpnessOf(h.Weapon), cost = h.Sharp - after;
            if (after < 0 || cost <= 0) return 0;
            int back = (int)TooMuch(_paidSharpness, Now, cost);
            if (back <= 0) return 0;
            if (Mem.TryWrite(h.Weapon + Sharpness, after + back)) return back;
            Count("sharpness that could not be given back");
            return 0;
        }

        /// <summary>-1 when there is no weapon in use.</summary>
        private static int SharpnessOf(long weapon) =>
            weapon != 0 && (Mem.Read<byte>(weapon + UnitState) & 0x0E) != 0 && Mem.TryRead(weapon + Sharpness, out int sharp) && sharp is >= 0 and < 10000 ? sharp : -1;

        // =====================================================================
        // for the log: did the mantle really stay?
        // =====================================================================
        private readonly ConcurrentQueue<(double At, long Player, float Before)> _mantleChecks = new();
        private int _guarded, _notGuarded, _mantleKept, _mantleLost;

        private void ForgetHits() => _guarded = _notGuarded = _mantleKept = _mantleLost = 0;

        private void CheckMantles(double now)
        {
            while (_mantleChecks.TryPeek(out var check) && check.At <= now)
            {
                _mantleChecks.TryDequeue(out _);
                if (check.Player != _player || !_inQuest) continue;
                float time = MantleTime(check.Player);
                if (time > 0) _mantleKept++; else _mantleLost++;
                Write($"MANTLE after a guarded hit that always ends it: {(time > 0 ? "KEPT" : "gone")}, time left {F(check.Before)} -> {F(time)}");
            }
        }

        private static float Health(long player) => Mem.Read<float>(Mem.Read<long>(player + PlayerHealth) + HealthNow);
        private static float Stamina(long player) => Mem.Read<float>(Mem.Read<long>(player + PlayerStamina) + StaminaNow);

        /// <summary>The longest time left of a worn tool (the timers of tools that are not worn are 0).</summary>
        private static float MantleTime(long player)
        {
            var b = Mem.ReadBytes(Mem.Read<long>(player + PlayerTools) + ToolTimers, ToolCount * 4);
            float most = 0;
            for (int i = 0; b != null && i < ToolCount; i++)
            {
                float t = BitConverter.ToSingle(b, i * 4);
                if (float.IsFinite(t) && t > most) most = t;
            }
            return most;
        }
    }
}
