// Attacks.cs - the guard type of the monsters' attacks: which ones are changed, the change itself and putting it back.
//
// A collision file of a monster names its attack list; every attack has an own index number, a knockback kind and a guard type.
// Only files in a monster's own folder are used, and only of monsters that are loaded now.
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GuardEverything
{
    public partial class Plugin
    {
        private const uint Unblockable = 2, GuardUpAnyFacing = 3;

        // every resource object of the game: its class, its path and how often it is used (0 = let go)
        private const int ResourcePath = 0x0C, ResourceUses = 0x5C, PathLength = 0x50;
        private const long CollisionClass = 0x33E9CE8;
        // a collision file and its attack list
        private const int CollisionMoves = 168, CollisionAttacks = 184;
        private const int ListKind = 168, ListCount = 184, ListData = 200;
        private const int AttackIndex = 0x08, AttackKnockback = 0xA0, AttackGuard = 0xD8, AttackBytes = 0xE8;
        private const int MovesData = 168, MovesCount = 176, MoveSize = 72, MoveAttack = 32, MoveName = 64;
        private const int MonsterCollisions = 1704, CollisionSlots = 208, CollisionSlotCount = 8;

        // what an attack does to a hunter: damage, fixed damage, element (1..5: the blight comes from the kind alone, also without
        // element damage), build-ups, and four marks that weaken him
        private const int AttackDamage = 0x20, AttackFixed = 0x24, AttackElementKind = 0x38, AttackElement = 0x44, AttackWeakens = 0x78, AttackTargets = 0x0C, AttackTicks = 0xE0, AttackTickTime = 0xE4;
        // poison, deadly poison, paralysis, sleep, blast, slime, bleeding, effluvia. Stun (0x68) and exhaust (0x6C) alone are no reason
        private static readonly int[] BuildUps = { 0x50, 0x54, 0x58, 0x5C, 0x60, 0x64, 0x70, 0x74 };

        // Knockback kinds that hold or pull the hunter. The game looks at the guard first: after a guard none of this begins, and a
        // monster only starts to hold a hunter when the hunter's own "caught" action begins. (48 and 51 pull in another way;
        // whether a guard stops that pull is not known.) 20 and 21 are heavy slams, not pins.
        private static readonly HashSet<uint> PinKinds = new() { 1, 2, 48, 49, 51, 59, 61 };

        // knockback kinds that make a hunter flinch, or stagger, throw, freeze or stop him, also without any damage
        private static readonly HashSet<uint> ReactionKinds = new() { 0, 3, 5, 6, 10, 11, 16, 17, 18, 19, 20, 21, 37, 46, 62, 63, 73 };

        /// <summary>
        /// Why an unblockable attack stays as it is, or null = it is changed. The game takes stamina for every guarded hit, also for
        /// one without damage. Attacks that do nothing to a hunter (the area of a gesture, breaking of terrain) can hit in
        /// every frame, so a guard against them would only empty the stamina.
        /// </summary>
        internal static string WhyLeft(byte[] attack, bool guardPins, bool forcedEnd = false)
        {
            uint kind = System.BitConverter.ToUInt32(attack, AttackKnockback);
            if (kind is 14 or 15 or 25 or 26) return kind == 14 ? "a check between monsters" : "the game does not ask the guard for this kind";
            if (PinKinds.Contains(kind)) return guardPins ? null : "a pin, grab or pull, and the setting for them is off";
            return forcedEnd || ReactionKinds.Contains(kind) || HurtsHunters(attack) ? null : "does nothing to a hunter";
        }

        private static bool HurtsHunters(byte[] attack)
        {
            bool Has(int at) => System.BitConverter.ToSingle(attack, at) > 0;
            return Has(AttackDamage) || Has(AttackFixed) || Has(AttackElement) || System.BitConverter.ToInt32(attack, AttackElementKind) is >= 1 and <= 5 || BuildUps.Any(Has) || System.BitConverter.ToUInt32(attack, AttackWeakens) != 0;
        }

        /// <summary>What the log tells about an attack.</summary>
        private static string Values(byte[] attack)
        {
            float V(int at) => System.BitConverter.ToSingle(attack, at);
            string text = $"for {X(System.BitConverter.ToUInt32(attack, AttackTargets))}, knockback {System.BitConverter.ToUInt32(attack, AttackKnockback)}, damage {F(V(AttackDamage))}, fixed {F(V(AttackFixed))}, element {System.BitConverter.ToInt32(attack, AttackElementKind)}: {F(V(AttackElement))}";
            for (int at = 0x50; at <= 0x74; at += 4) if (V(at) != 0) text += $", +{X(at)} {F(V(at))}";
            return attack[AttackTicks] == 0 ? text : text + $", hits every {F(V(AttackTickTime))}";
        }

        private bool IsAt(long address, long rva) => Mem.TryRead(address, out long v) && v == _game.Base + rva;

        /// <summary>The address still holds this resource and the game still uses it.</summary>
        private bool IsResource(long address, long rva, string path) =>
            IsAt(address, rva) && Mem.TryRead(address + ResourceUses, out uint uses) && uses != 0 && PathAt(address) == path;

        private static string PathAt(long resource)
        {
            string p = Mem.ReadText(resource + ResourcePath, PathLength);
            return p == null ? null : PathKey(p);
        }

        // =====================================================================
        // the collision files that are loaded
        // =====================================================================
        private sealed class Collision
        {
            public long Address;
            public string Path, Species;
            public double NextTry, GiveUp;
            public bool Done;
        }

        private readonly Dictionary<long, Collision> _collisions = new();
        private readonly Dictionary<string, long> _collisionAt = new();         // path -> address (the game keeps one object per path)
        private readonly Dictionary<long, string> _species = new();             // loaded monster -> species
        private readonly HashSet<(string File, int Attack)> _forcedEnds = new(); // attacks of shells with a forced end (Shells.cs)
        private volatile bool _scanAgain;

        private void AddCollision(long address, string path, string species, double at)
        {
            if (_collisionAt.TryGetValue(path, out long old) && old != address) DropCollision(old);
            if (_collisions.TryGetValue(address, out var c)) { if (c.Path != path) _collisionAt.Remove(c.Path); }
            else
            {
                if (_collisions.Count >= 2048) DropCollision(_collisions.Values.MinBy(x => x.GiveUp).Address);
                _collisions[address] = c = new Collision { Address = address };
            }
            c.Path = path;
            c.Species = species;
            c.NextTry = at + 1;         // the file is still being read when the loader tells about it
            c.GiveUp = at + 30;
            c.Done = false;
            _collisionAt[path] = address;
        }

        private void DropCollision(long address)
        {
            if (_collisions.Remove(address, out var c) && _collisionAt.TryGetValue(c.Path, out long at) && at == address) _collisionAt.Remove(c.Path);
        }

        private void ScanAgain()
        {
            foreach (var c in _collisions.Values) c.Done = false;
        }

        /// <summary>Which species are here, and their collision files if the loader's event for them was missed.</summary>
        private void LookAtMonsters(double now)
        {
            foreach (long monster in _monsters.Keys)
            {
                if (_species.ContainsKey(monster)) continue;
                long set = Mem.Read<long>(monster + MonsterCollisions);
                for (int i = 0; set != 0 && i < CollisionSlotCount; i++)
                {
                    long file = Mem.Read<long>(set + CollisionSlots + i * 8);
                    if (file == 0 || !IsAt(file, CollisionClass) || Mem.Read<uint>(file + ResourceUses) == 0) continue;
                    string path = PathAt(file), species = SpeciesOf(path);
                    if (species == null) continue;
                    if (_species.TryAdd(monster, species)) { _names[monster] = NameOf(monster, species); Write($"MONSTER {X(monster)} is {_names[monster]}"); }
                    if (!_collisions.ContainsKey(file)) AddCollision(file, path, species, now - 1);
                }
            }
        }

        // =====================================================================
        // changing the guard types
        // =====================================================================
        private sealed class ChangedAttack
        {
            public long Resource, List, Attack;     // attack list resource, its array, the attack
            public int Index;
            public uint OwnIndex, Value;            // the attack's own index number, and the value written here
        }

        /// <summary>An attack for the hooks and the log. Why = why it was left as it is, null when it was changed.</summary>
        private sealed class AttackInfo
        {
            public string Path, Name, Why;
            public int Index;
            public uint Kind;
            public bool IsPin => PinKinds.Contains(Kind);
            public override string ToString() => $"{Path} attack {Index}{(string.IsNullOrEmpty(Name) ? "" : " " + Name)}";
        }

        private readonly Dictionary<long, ChangedAttack> _attacks = new();              // by the address of the attack
        private readonly ConcurrentDictionary<long, AttackInfo> _attackInfo = new();    // the same attacks for the hooks
        private readonly ConcurrentDictionary<long, AttackInfo> _leftInfo = new();      // only for the log: unblockable ones that were left
        private readonly HashSet<string> _leftWritten = new();
        private int _attacksChanged;

        /// <summary>One file per call, so the work is spread over the frames.</summary>
        private void ChangeNextCollision(double now)
        {
            if (_scanAgain) { _scanAgain = false; PutBack("the settings changed"); }
            foreach (var c in _collisions.Values)
            {
                if (c.Done || now < c.NextTry || !_species.ContainsValue(c.Species)) continue;
                if (!IsResource(c.Address, CollisionClass, c.Path)) DropCollision(c.Address);
                else if (ChangeAttacks(c) || now > c.GiveUp) c.Done = true;
                else c.NextTry = now + 1;
                return;
            }
        }

        /// <summary>False when the attack list is not there yet.</summary>
        private bool ChangeAttacks(Collision c)
        {
            long resource = Mem.Read<long>(c.Address + CollisionAttacks);
            if (!ReadList(resource, out long list, out int count, out bool monsters)) return false;
            if (!monsters) return true;
            Dictionary<int, string> names = null;
            int changed = 0, left = 0;
            for (int i = 0; i < count; i++)
            {
                long attack = Mem.Read<long>(list + i * 8L);
                var b = attack == 0 ? null : Mem.ReadBytes(attack, AttackBytes);
                if (b == null) continue;
                uint own = System.BitConverter.ToUInt32(b, AttackIndex), kind = System.BitConverter.ToUInt32(b, AttackKnockback), guard = System.BitConverter.ToUInt32(b, AttackGuard);
                bool ours = _attacks.TryGetValue(attack, out var known) && known.Value == guard;
                if (guard != Unblockable && !ours) continue;
                var info = new AttackInfo { Path = c.Path, Index = i, Kind = kind, Why = WhyLeft(b, _config.GuardPins, _forcedEnds.Contains((c.Path, i))) };
                if (LogOn)
                {
                    names ??= MoveNames(c.Address);
                    names.TryGetValue(i, out info.Name);
                }
                if (info.Why != null)
                {
                    left++;
                    if (!LogOn || _leftInfo.Count > 20000) continue;
                    _leftInfo[attack] = info;
                    if (_leftWritten.Add(info.ToString())) Write($"LEFT {info}: {info.Why} ({Values(b)})");
                    continue;
                }
                if (guard == GuardUpAnyFacing) { _attackInfo[attack] = info; continue; }       // changed before
                // still used, and still the same attack at the same place
                if (Mem.Read<uint>(c.Address + ResourceUses) == 0 || Mem.Read<long>(list + i * 8L) != attack) break;
                if (!Mem.TryWrite(attack + AttackGuard, GuardUpAnyFacing)) { Count("attacks that could not be written"); continue; }
                _attacks[attack] = new ChangedAttack { Resource = resource, List = list, Attack = attack, Index = i, OwnIndex = own, Value = GuardUpAnyFacing };
                _attackInfo[attack] = info;
                _leftInfo.TryRemove(attack, out _);
                if (LogOn) Write($"CHANGED {info}: guard type {guard} -> {GuardUpAnyFacing} ({Values(b)})");
                changed++;
            }
            _attacksChanged += changed;
            if (changed + left > 0) Write($"FILE {c.Path}: {count} attacks, {changed} changed, {left} unblockable ones left as they are");
            return true;
        }

        /// <summary>An attack list. False when it is not loaded; monsters = it belongs to monsters.</summary>
        private static bool ReadList(long resource, out long list, out int count, out bool monsters)
        {
            list = 0;
            count = 0;
            monsters = false;
            if (resource == 0 || !Mem.TryRead(resource + ListKind, out byte kind) || !Mem.TryRead(resource + ListCount, out uint n) || !Mem.TryRead(resource + ListData, out list)) return false;
            if (n == 0 || list == 0) return false;
            monsters = kind is 2 or 4 && n < 4096;
            count = (int)System.Math.Min(n, 4095);
            return true;
        }

        private void PutAttacksBack(out int back, out int gone)
        {
            back = gone = 0;
            foreach (var a in _attacks.Values.ToArray())
            {
                if (!StillOurs(a)) gone++;
                else if (Mem.TryWrite(a.Attack + AttackGuard, Unblockable)) back++;
                else continue;      // still changed: tried again a second later
                _attacks.Remove(a.Attack);
                _attackInfo.TryRemove(a.Attack, out _);
            }
        }

        /// <summary>The memory still holds the attack that was changed, with the value that was written.</summary>
        private static bool StillOurs(ChangedAttack a) =>
            ReadList(a.Resource, out long list, out int count, out bool monsters) && monsters && list == a.List && a.Index < count
            && Mem.Read<long>(list + a.Index * 8L) == a.Attack && Mem.TryRead(a.Attack + AttackIndex, out uint own) && own == a.OwnIndex
            && Mem.TryRead(a.Attack + AttackGuard, out uint value) && value == a.Value;

        // =====================================================================
        // names of the moves, for the log
        // =====================================================================
        private static Dictionary<int, string> MoveNames(long collision)
        {
            var names = new Dictionary<int, string>();
            long moves = Mem.Read<long>(collision + CollisionMoves), data = moves == 0 ? 0 : Mem.Read<long>(moves + MovesData);
            int count = moves == 0 ? 0 : Mem.Read<int>(moves + MovesCount);
            if (data == 0 || count > 4096) return names;
            for (int i = 0; i < count; i++)
                if (ReadMove(collision, i, out int attack, out string name) && name.Length > 0) names.TryAdd(attack, name);
            return names;
        }

        /// <summary>One move of a collision file: the attack it uses and its name.</summary>
        private static bool ReadMove(long collision, int index, out int attack, out string name)
        {
            attack = -1;
            name = "";
            long moves = Mem.Read<long>(collision + CollisionMoves), data = moves == 0 ? 0 : Mem.Read<long>(moves + MovesData);
            if (data == 0 || index < 0 || index >= Mem.Read<int>(moves + MovesCount)) return false;
            if (!Mem.TryRead(data + index * (long)MoveSize + MoveAttack, out attack)) return false;
            long text = Mem.Read<long>(data + index * (long)MoveSize + MoveName);
            int length = text == 0 ? 0 : Mem.Read<int>(text + 4);
            var b = length is > 0 and <= 256 ? Mem.ReadBytes(text + 8, length) : null;
            if (b != null) name = Encoding.UTF8.GetString(b).TrimEnd('\0');
            return true;
        }
    }
}
