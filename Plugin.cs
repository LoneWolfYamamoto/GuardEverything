// Guard Everything - a SharpPluginLoader plugin for Monster Hunter World: Iceborne (game build 421810).
//
// With the skill Guard Up equipped, monster attacks that can not be guarded at all become guardable, of every monster.
//
// How it works
//   Every attack of a monster has a guard type: 2 = can not be guarded, 4 = only with Guard Up, facing the attack, 3 = only with
//   Guard Up, any facing. In a quest, on an expedition and in the Guiding Lands this plugin changes the 2 of the attacks of the
//   monsters that are there to 3, in memory only. Not to 4: blasts and beams measure the facing from their own axis, so a hunter
//   who faces the monster could still fail. Some attacks also carry a mark that brings the hunter's health to 0 whatever the
//   guard did; for these the mark is changed to the game's own "always hits" mark, which has no forced end. A hunter who does
//   not guard is still ended: for the time of such a hit the attack has its own mark again.
//   Unblockable attacks that do nothing to a hunter (gestures, breaking of terrain) stay as they are: a guard against them would
//   only cost stamina. For the same reason hits that come very fast cost stamina and sharpness once per half second, not every time.
//   An "always hits" attack ends a worn mantle. When it was guarded, that one event is taken back, so the mantle stays.
//   All values are put back when the quest ends or the field is left, when Guard Up is taken off, and when the mod is turned
//   off or unloaded. Attacks that already have another guard type are never touched, and no file is changed.
//
// With other hunters
//   The changed values are in this PC's memory only and nothing about them is sent. Every PC works out the hits on its own
//   hunter, so only your hunter gains from them, also when the monster is run by another hunter's PC. The others keep the game's
//   rules, unless they use the mod themselves.
//
// Files: Plugin.cs (settings and when the changes apply), Attacks.cs (guard types), Shells.cs (the forced end), Hits.cs (what
// happened to a hit, the mantle, the stamina and the sharpness), HitLog.cs (only for the log), Core.cs (config, log, quest state), Memory.cs.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Ui = EmbeddedModMenu.Ui;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Configuration;
using SharpPluginLoader.Core.Resources;

namespace GuardEverything
{
    public class Config : IConfig
    {
        public string Name { get; set; } = "GuardEverything";
        // SharpPluginLoader's config-format field. This is not the mod version.
        public string Version { get; set; } = "1";
        public bool Enabled { get; set; } = true;
        // A mantle stays on when you guard an attack that always ends it (the nova).
        public bool KeepMantle { get; set; } = true;
        // Also change pins and grabs (and pulls, but a pull may still move the hunter). Off: they stay as they are in the game.
        public bool GuardPins { get; set; } = true;
        // Language of the settings screen: "en" or "ja".
        public string Language { get; set; } = "en";
        // Writes logs\GuardEverything_<date>.log in the plugin's folder.
        public bool WriteLog { get; set; } = false;
    }

    public partial class Plugin
    {
        private const string ModName = "GuardEverything";
        // the three skills the game's guard check accepts as Guard Up (157 is the one of armour and decorations)
        private static readonly int[] GuardUp = { 157, 138, 193 };

        // the player's skills: one row number per skill, 0 = not equipped
        private const int PlayerSkills = 0x126D8, SkillRows = 0x84, SkillRowSize = 0x18;

        private static readonly CodePlace[] CodePlaces =
        {
            new("player hit", PlayerHitStart, 0x1217E50),
            new("guard check", GuardCheckStart, 0x121B5E0),
            // these three prove the mantle event: where it is posted, how it is stored and where the mantle reads it
            new("mantle event", "40 84 F6 74 13 48 8B 4F 60 BA E6 00 00 00 E8", 0x1218A99),
            new("event store", "8B C2 44 8B D2 48 C1 E8 05 41 83 E2 1F 4C 8D 04 85 00 00 00 00 45 8B 8C 08 38 89 00 00 41 8B C1 44 0F AB D0 " +
                               "41 89 84 08 38 89 00 00 41 8B 84 08 68 89 00 00", 0x1F604B0),
            new("mantle reader", "8B 88 54 89 00 00 C1 E9 06 F6 C1 01 74 0B", 0x1191581),
        };

        private volatile bool _guardUp;
        private long _collisionKind, _shellKind;        // the game's class descriptions of the two resource kinds

        private string SettingsText() => $"enabled={_config.Enabled}, keep mantle={_config.KeepMantle}, guard pins={_config.GuardPins}, log={LogOn}";

        private string StartFeature()
        {
            _collisionKind = MtDti.Find("rObjCollision")?.Instance ?? 0;
            _shellKind = MtDti.Find("rShellParam")?.Instance ?? 0;
            if (_collisionKind == 0 || _shellKind == 0) return "the game's resource classes were not found";
            return StartHits();
        }

        partial void FeaturePlayer(long player)
        {
            if (player == 0) return;        // loading: the last answer stays
            long skills = Mem.Read<long>(player + PlayerSkills);
            int skill = skills == 0 ? 0 : System.Array.Find(GuardUp, id => Mem.Read<int>(skills + SkillRows + id * SkillRowSize) != 0);
            if (skill != 0 == _guardUp) return;
            _guardUp = skill != 0;
            Write($"SKILL Guard Up {(_guardUp ? $"equipped (skill {skill})" : "not equipped")}");
        }

        // =====================================================================
        // what the game loads (any thread): only remembered here, read later
        // =====================================================================
        private readonly record struct Load(long Address, string Path, string Species, double At, bool Shell);
        private readonly ConcurrentQueue<Load> _loads = new();

        public void OnResourceLoad(Resource resource, MtDti dti, string path, LoadFlags flags)
        {
            if (!_ready || resource == null || dti == null || path == null) return;
            try
            {
                long kind = dti.Instance;
                bool shell = kind == _shellKind;
                if (!shell && kind != _collisionKind) return;
                string key = PathKey(path), species = SpeciesOf(key);
                if (species == null || resource.Instance == 0 || _loads.Count > 20000) return;
                _loads.Enqueue(new Load(resource.Instance, key, species, Now, shell));
            }
            catch (System.Exception e) { Error("resource", e); }
        }

        internal static string PathKey(string path)
        {
            string p = path.Replace('/', '\\').ToLowerInvariant();
            return p.StartsWith("assets\\") ? p.Substring(7) : p;
        }

        /// <summary>"em013" for em\em013\..., "ems055" for em\ems055\..., null for everything else (shared files, for example).</summary>
        internal static string SpeciesOf(string key)
        {
            if (key == null || !key.StartsWith("em\\em", System.StringComparison.Ordinal)) return null;
            int from = 3, at = key.Length > 5 && key[5] == 's' ? 6 : 5, digits = at;
            while (at < key.Length && char.IsAsciiDigit(key[at])) at++;
            return at > digits && at < key.Length && key[at] == '\\' ? key.Substring(from, at - from) : null;
        }

        // =====================================================================
        // when the changes apply. Everything here and in Attacks.cs / Shells.cs runs inside _work.
        // =====================================================================
        private double _lastWanted, _nextChange, _nextPutBack;

        /// <summary>The attacks may be changed now.</summary>
        private bool Wanted => Allowed && _guardUp;

        partial void FeatureTick(double now)
        {
            while (_loads.TryDequeue(out var load))
            {
                if (load.Shell) AddShellLoad(load);
                else AddCollision(load.Address, load.Path, load.Species, load.At);
            }
            LookAtShells(now);
            CheckMantles(now);
            StepHitLog(now);
            if (Wanted)
            {
                _lastWanted = now;
                if (now >= _nextChange) { _nextChange = now + 0.05; ChangeNextCollision(now); }
            }
            else if (AnythingChanged && now - _lastWanted > 2 && now >= _nextPutBack)       // one odd reading of the skill is not a reason yet
            {
                _nextPutBack = now + 1;
                PutBack(!_inQuest ? "no quest" : "Guard Up is not equipped");
            }
        }

        partial void FeatureSlowTick(double now)
        {
            LookAtMonsters(now);
            if (Wanted) ChangeShells();
        }

        partial void FeatureQuestStart()
        {
            PutBack("a new quest starts");
            ForgetHits();
            ForgetHitLog();
        }

        partial void FeatureQuestEnd(string why)
        {
            PutBack(why);
            EndHitLog(why);
        }

        partial void FeatureStop(string why) => PutBack(why);
        partial void FeatureMonsterGone(long monster)
        {
            _species.Remove(monster);
            _names.Remove(monster);
        }


        private bool AnythingChanged => _attacks.Count > 0 || _ownShells.Count > 0;

        private void PutBack(string why)
        {
            if (!AnythingChanged) { ScanAgain(); return; }
            int shells = _ownShells.Count, attacks = _attacks.Count;
            PutShellsBack(out int shellsBack, out int shellsGone);
            PutAttacksBack(out int attacksBack, out int attacksGone);
            ScanAgain();
            _backInQuest += shellsBack + attacksBack;
            Write($"PUT BACK ({why}): attacks {attacksBack} of {attacks} ({attacksGone} let go or changed by the game), " +
                  $"forced ends {shellsBack} of {shells} ({shellsGone} let go or changed by the game), still to do: {_attacks.Count + _ownShells.Count}");
        }

        // =====================================================================
        // log and settings screen
        // =====================================================================
        private int _backInQuest;

        partial void FeatureSummary(StringBuilder text)
        {
            text.Append($" | attacks changed {_attacksChanged}, forced ends changed {_shellsChanged}, put back {_backInQuest}, still changed {_attacks.Count + _ownShells.Count}" +
                        $" | hits by changed attacks: guarded {_guarded}, not guarded {_notGuarded} | mantle kept {_mantleKept}, lost anyway {_mantleLost}");
            _attacksChanged = _shellsChanged = _backInQuest = 0;
        }

        private string FeatureState() => _guardUp
            ? T($"Attacks here you can now guard: {_attacks.Count}", $"ここで、ガードできるようにした攻撃：{_attacks.Count} 個")
            : T("The skill Guard Up is not equipped, so nothing changes.", "スキルのガード強化が付いていないので、何も変わりません。");

        private void DrawFeature()
        {
            bool keep = _config.KeepMantle;
            if (Ui.Check("mantle", T("Keep the mantle", "装衣を残す"), ref keep,
                         T("Some attacks, such as novas, always end your mantle. It stays on when you guard them.",
                           "大技などには、着ている装衣を必ず終わらせる攻撃があります。ガードすれば、装衣が残ります。"))) { _config.KeepMantle = keep; Changed(); }
            bool pins = _config.GuardPins;
            if (Ui.Check("pins", T("Guard pins and grabs", "押さえ込みとつかみもガード"), ref pins,
                         T("Pulls too, but a pull may still move you.", "引き寄せもガードできますが、体が動くことがあります。"))) SetPins(pins);
        }

        private void SetPins(bool on)
        {
            if (_config.GuardPins == on) return;
            _config.GuardPins = on;
            Changed();
            _scanAgain = true;
        }

        private void ResetFeature()
        {
            _config.KeepMantle = true;
            SetPins(true);
        }
    }
}
