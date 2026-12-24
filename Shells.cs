// Shells.cs - attacks that bring the hunter's health to 0 even when they were guarded (Fatalis's nova is one).
//
// A shell is something a monster sends out: a breath, a blast. Its settings file has a special kind. Three of the kinds force the
// end of the hunter after the hit was handled, whatever the guard did. The kind "always hits" does the same without the forced
// end. Only shells of the monsters that are there are changed. When your hunter is hit without guarding, the shell has its own
// kind again for the time of that hit, so the end comes as in the game.
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace GuardEverything
{
    public partial class Plugin
    {
        private const long ShellClass = 0x33EBC68;
        private const int ShellCollision = 0x198, ShellMove = 0x1A0, ShellKind = 0x3A8;
        private const int AlwaysHits = 0x72;

        /// <summary>The kinds with a forced end.</summary>
        internal static bool IsForcedEnd(int kind) => kind is 0x71 or 0x6B or 0x6D;

        private sealed class Shell
        {
            public long Address, Collision, Resource, List, Attack;
            public string Path, Species, CollisionPath, Text;
            public int Move, Index, OwnKind;
        }

        private struct ShellLoad { public long Address; public string Path, Species; public double NextTry, GiveUp; }

        private readonly Queue<ShellLoad> _shellLoads = new();
        private readonly Dictionary<long, Shell> _shells = new();                   // shells with a forced end, by address
        private readonly ConcurrentDictionary<long, int> _ownShells = new();        // the ones that hold the changed kind now -> their own kind (also for the hooks)
        private readonly object _kindLock = new();                                  // held only while a kind is looked at and written, never during a hit
        private int _shellsChanged;

        private void AddShellLoad(in Load load)
        {
            if (_shellLoads.Count < 8000)
                _shellLoads.Enqueue(new ShellLoad { Address = load.Address, Path = load.Path, Species = load.Species, NextTry = load.At + 1, GiveUp = load.At + 30 });
        }

        /// <summary>Reads the shells that were loaded a second ago, a few per frame. Nothing is written here.</summary>
        private void LookAtShells(double now)
        {
            for (int i = 0; i < 8 && _shellLoads.Count > 0 && _shellLoads.Peek().NextTry <= now; i++)
            {
                var load = _shellLoads.Dequeue();
                if (LookAtShell(load)) continue;
                if (now > load.GiveUp) { Count("forced ends whose attack could not be read, left as they are"); continue; }
                load.NextTry = now + 1;
                _shellLoads.Enqueue(load);
            }
        }

        /// <summary>False when the shell's files are not there yet.</summary>
        private bool LookAtShell(in ShellLoad load)
        {
            if (!IsResource(load.Address, ShellClass, load.Path) || !Mem.TryRead(load.Address + ShellKind, out int kind)) return true;
            if (_shells.TryGetValue(load.Address, out var known))
            {
                if (known.Path == load.Path && kind == AlwaysHits && _ownShells.ContainsKey(load.Address)) return true;     // changed here, still in place
                ForgetShell(load.Address);      // loaded again, or another shell at this address
            }
            if (!IsForcedEnd(kind)) return true;
            long collision = Mem.Read<long>(load.Address + ShellCollision);
            string path = collision == 0 ? null : PathAt(collision);
            if (path == null) return false;
            if (SpeciesOf(path) != load.Species) { Count("forced ends of a shared file, left as they are"); return true; }
            var s = new Shell { Address = load.Address, Path = load.Path, Species = load.Species, Collision = collision, CollisionPath = path, OwnKind = kind };
            if (!Mem.TryRead(load.Address + ShellMove, out s.Move) || !ReadShellAttack(s, out s.Index, out s.Resource, out s.List, out s.Attack, out s.Text)) return false;

            foreach (var old in _shells.Values.Where(x => x.Path == s.Path).ToArray())      // the game keeps one object per path
            {
                PutShellBack(old);
                ForgetShell(old.Address);
            }
            if (_shells.Count >= 256 || _shells.Values.Count(x => x.Species == s.Species) >= 32) { Count("forced ends over the limit, left as they are"); return true; }
            _shells[s.Address] = s;
            if (_forcedEnds.Count < 1024 && _forcedEnds.Add((path, s.Index)) && _collisionAt.TryGetValue(path, out long at)
                && _collisions.TryGetValue(at, out var file)) file.Done = file.Again = false;      // this attack is then changed in any case
            Write($"FORCED END found: {s.Path} kind {X(kind)}, attack {s.Index} {s.Text} of {path}, damage {F(Mem.Read<float>(s.Attack + AttackDamage))}, fixed {F(Mem.Read<float>(s.Attack + AttackFixed))}");
            return true;
        }

        /// <summary>The attack a shell uses, through its collision file.</summary>
        private bool ReadShellAttack(Shell s, out int index, out long resource, out long list, out long attack, out string name)
        {
            index = -1;
            resource = list = attack = 0;
            name = "";
            if (!IsResource(s.Collision, CollisionClass, s.CollisionPath) || !ReadMove(s.Collision, s.Move, out index, out name)) return false;
            resource = Mem.Read<long>(s.Collision + CollisionAttacks);
            if (!ReadList(resource, out list, out int count, out bool monsters) || !monsters || index < 0 || index >= count) return false;
            attack = Mem.Read<long>(list + index * 8L);
            return attack != 0 && Mem.TryRead(attack + AttackIndex, out uint own) && own == (uint)index;
        }

        /// <summary>The address still holds this very shell with the same files behind it. kind = its kind now.</summary>
        private bool ShellIsSame(Shell s, out int kind)
        {
            kind = 0;
            return IsResource(s.Address, ShellClass, s.Path) && Mem.Read<long>(s.Address + ShellCollision) == s.Collision
                && Mem.TryRead(s.Address + ShellMove, out int move) && move == s.Move
                && ReadShellAttack(s, out int index, out long resource, out long list, out long attack, out _)
                && index == s.Index && resource == s.Resource && list == s.List && attack == s.Attack
                && Mem.TryRead(s.Address + ShellKind, out kind);
        }

        private void ForgetShell(long address)
        {
            _shells.Remove(address);
            _ownShells.TryRemove(address, out _);
        }

        /// <summary>Once per second while the changes apply.</summary>
        private void ChangeShells()
        {
            foreach (var s in _shells.Values.ToArray())
            {
                bool own = _ownShells.ContainsKey(s.Address);
                if (!ShellIsSame(s, out int kind)) { PutShellBack(s); ForgetShell(s.Address); Count("forced ends no longer in memory"); continue; }
                if (own && kind == AlwaysHits) continue;
                _ownShells.TryRemove(s.Address, out _);
                if (kind != s.OwnKind) { ForgetShell(s.Address); Count("forced ends with another kind now, left as they are"); continue; }
                if (!_species.ContainsValue(s.Species)) continue;
                if (!Mem.TryWrite(s.Address + ShellKind, AlwaysHits)) { Count("forced ends that could not be written"); continue; }
                _ownShells[s.Address] = s.OwnKind;
                _shellsChanged++;
                Write($"CHANGED {s.Path}: kind {X(kind)} (forced end) -> {X(AlwaysHits)} (always hits), attack {s.Index} {s.Text}");
            }
        }

        private void PutShellsBack(out int back, out int gone)
        {
            back = gone = 0;
            foreach (long address in _ownShells.Keys.ToArray())
            {
                lock (_kindLock)
                {
                    if (!_shells.TryGetValue(address, out var s) || !HoldsOurKind(s)) { gone++; ForgetShell(address); }
                    else if (PutShellBack(s)) back++;
                }
            }
        }

        /// <summary>Changed here, and nobody else wrote another kind. (Its own kind is there while a hit without a guard is handled.)</summary>
        private bool HoldsOurKind(Shell s) =>
            _ownShells.ContainsKey(s.Address) && IsResource(s.Address, ShellClass, s.Path) && Mem.TryRead(s.Address + ShellKind, out int kind) && (kind == AlwaysHits || kind == s.OwnKind);

        /// <summary>Writes the shell's own kind back when it was changed here and is still the same shell.</summary>
        private bool PutShellBack(Shell s)
        {
            lock (_kindLock) return HoldsOurKind(s) && Mem.TryWrite(s.Address + ShellKind, s.OwnKind) && _ownShells.TryRemove(s.Address, out _);
        }

        // from the hook, around a hit on your hunter who is not guarding
        private bool LendOwnKind(long shell, int kind)
        {
            lock (_kindLock) return _ownShells.ContainsKey(shell) && Mem.TryWrite(shell + ShellKind, kind);
        }

        private void EndOwnKind(long shell, int kind)
        {
            // put back meanwhile (the quest ended): it stays as it is. A failed write is made up for by the next look at the shells
            lock (_kindLock)
                if (_ownShells.ContainsKey(shell) && Mem.TryRead(shell + ShellKind, out int now) && now == kind) Mem.TryWrite(shell + ShellKind, AlwaysHits);
        }
    }
}
