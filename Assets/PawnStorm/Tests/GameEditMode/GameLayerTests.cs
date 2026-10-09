using System.IO;
using System.Linq;
using NUnit.Framework;
using PawnStorm.Core;
using UnityEditor;
using UnityEngine;

namespace PawnStorm.Game.Tests
{
    public class SettingsStoreTests
    {
        string _path;

        [SetUp] public void SetUp() => _path = Path.Combine(Path.GetTempPath(), "pawnstorm_test_" + System.Guid.NewGuid().ToString("N"), "settings.json");

        [TearDown]
        public void TearDown()
        {
            string dir = Path.GetDirectoryName(_path);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void MissingFile_GivesDefaults()
        {
            var s = SettingsStore.Load(_path, new RuleSet());
            Assert.AreEqual(FailedAttackOutcome.WinnerTakesSquare, s.rules.FailedAttackOutcome);
            Assert.IsTrue(s.sound);
        }

        [Test]
        public void SaveLoad_RoundTrips()
        {
            var s = new UserSettings { rules = RulePresets.Chaos(), sound = false, coordinates = false, timeControlIndex = 1 };
            s.rules.QueenPower = 12.5f;
            s.rules.RiskyCapturePolicy = RiskyCapturePolicy.Allow;
            s.rules.MiniGameId = "hideseek";
            SettingsStore.Save(_path, s);
            s.rules.MiniGameId = "cards";
            SettingsStore.Save(_path, s); // second save replaces the existing file

            var back = SettingsStore.Load(_path, new RuleSet());
            Assert.AreEqual(1f, back.rules.UnderdogK);
            Assert.AreEqual(MiniGameMode.RandomEachDuel, back.rules.MiniGameMode);
            Assert.AreEqual(RiskyCapturePolicy.Allow, back.rules.RiskyCapturePolicy);
            Assert.AreEqual(12.5f, back.rules.QueenPower);
            Assert.AreEqual("cards", back.rules.MiniGameId);
            Assert.IsFalse(back.sound);
            Assert.IsFalse(back.coordinates);
            Assert.AreEqual(1, back.timeControlIndex);
            Assert.IsFalse(File.Exists(_path + ".tmp"));
        }

        [Test]
        public void OlderFileWithMissingFields_KeepsDefaults_AndClampsValues()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            File.WriteAllText(_path, "{\"version\":1,\"rules\":{\"UnderdogK\":7.0,\"FailedAttackOutcome\":1},\"sound\":false}");
            var s = SettingsStore.Load(_path, new RuleSet());
            Assert.AreEqual(1f, s.rules.UnderdogK, "clamped");
            Assert.AreEqual(FailedAttackOutcome.Bounce, s.rules.FailedAttackOutcome);
            Assert.AreEqual(9f, s.rules.QueenPower, "field absent from the file keeps its default");
            Assert.IsFalse(s.sound);
            Assert.IsTrue(s.coordinates);
        }

        [Test]
        public void LegacyFastAnimations_BecomesShorterDuelAnimation_UnlessNewFieldSaved()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            File.WriteAllText(_path, "{\"version\":1,\"rules\":{\"AnimationsFast\":true}}");
            Assert.AreEqual(0.42f, SettingsStore.Load(_path, new RuleSet()).rules.DuelAnimationSeconds, 1e-6f);
            File.WriteAllText(_path, "{\"version\":1,\"rules\":{\"AnimationsFast\":true,\"DuelAnimationSeconds\":0.2}}");
            Assert.AreEqual(0.2f, SettingsStore.Load(_path, new RuleSet()).rules.DuelAnimationSeconds, 1e-6f);
            File.WriteAllText(_path, "{\"version\":1,\"rules\":{\"AnimationsFast\":false}}");
            Assert.AreEqual(RuleSet.DefaultDuelAnimation, SettingsStore.Load(_path, new RuleSet()).rules.DuelAnimationSeconds);
        }

        [Test]
        public void Version1_OldSupportDefault_BecomesHalfPowerProportional_ButTweaksStay()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            File.WriteAllText(_path, "{\"version\":1,\"rules\":{\"SupportMode\":0,\"SupportFactor\":0.25}}");
            var s = SettingsStore.Load(_path, new RuleSet());
            Assert.AreEqual(SupportMode.Proportional, s.rules.SupportMode);
            Assert.AreEqual(0.5f, s.rules.SupportFactor);
            Assert.AreEqual(SettingsStore.CurrentVersion, s.version);

            File.WriteAllText(_path, "{\"version\":1,\"rules\":{\"SupportMode\":0,\"SupportFactor\":0.3}}");
            Assert.AreEqual(SupportMode.Flat, SettingsStore.Load(_path, new RuleSet()).rules.SupportMode, "a player's own tweak is kept");
            File.WriteAllText(_path, "{\"version\":1,\"rules\":{\"SupportMode\":0,\"SupportFactor\":0.25,\"DefenderSupportPerPiece\":2.0}}");
            Assert.AreEqual(SupportMode.Flat, SettingsStore.Load(_path, new RuleSet()).rules.SupportMode, "tuned flat values are kept");
            File.WriteAllText(_path, "{\"version\":2,\"rules\":{\"SupportMode\":0,\"SupportFactor\":0.25}}");
            Assert.AreEqual(SupportMode.Flat, SettingsStore.Load(_path, new RuleSet()).rules.SupportMode, "flat chosen after the change is kept");
        }

        [Test]
        public void OldDefaultRiskyPolicies_BecomeLoseOnCheck_ButChoicesStay()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            // Version 2 default WarnMate → 3 default ForbidCheck → 4 default LoseOnCheck.
            File.WriteAllText(_path, "{\"version\":2,\"rules\":{\"RiskyCapturePolicy\":0}}");
            Assert.AreEqual(RiskyCapturePolicy.LoseOnCheck, SettingsStore.Load(_path, new RuleSet()).rules.RiskyCapturePolicy);
            File.WriteAllText(_path, "{\"version\":3,\"rules\":{\"RiskyCapturePolicy\":2}}");
            Assert.AreEqual(RiskyCapturePolicy.LoseOnCheck, SettingsStore.Load(_path, new RuleSet()).rules.RiskyCapturePolicy);
            File.WriteAllText(_path, "{\"version\":4,\"rules\":{\"RiskyCapturePolicy\":2}}");
            Assert.AreEqual(RiskyCapturePolicy.ForbidCheck, SettingsStore.Load(_path, new RuleSet()).rules.RiskyCapturePolicy, "chosen after the change");
            File.WriteAllText(_path, "{\"version\":2,\"rules\":{\"RiskyCapturePolicy\":1}}");
            Assert.AreEqual(RiskyCapturePolicy.Allow, SettingsStore.Load(_path, new RuleSet()).rules.RiskyCapturePolicy);
            File.WriteAllText(_path, "{\"version\":3,\"rules\":{\"RiskyCapturePolicy\":0}}");
            Assert.AreEqual(RiskyCapturePolicy.WarnMate, SettingsStore.Load(_path, new RuleSet()).rules.RiskyCapturePolicy, "chosen after the change");
        }

        [Test]
        public void LegacyCustomMinutes_BecomeCustomSeconds_UnlessNewFieldSaved()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            File.WriteAllText(_path, "{\"version\":2,\"customMinutes\":12}");
            Assert.AreEqual(720, SettingsStore.Load(_path, new RuleSet()).customSeconds);
            File.WriteAllText(_path, "{\"version\":2,\"customMinutes\":12,\"customSeconds\":30}");
            Assert.AreEqual(30, SettingsStore.Load(_path, new RuleSet()).customSeconds);
        }

        [Test]
        public void Rename_CopiesSettingsFromOldProductFolder_OnlyWhenMissing()
        {
            string company = Path.Combine(Path.GetTempPath(), "chanchess_test_" + System.Guid.NewGuid().ToString("N"));
            string oldFile = Path.Combine(company, SettingsStore.OldProductFolder, "settings.json");
            string newFile = Path.Combine(company, "Chanchess", "settings.json");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(oldFile));
                File.WriteAllText(oldFile, "{\"sound\":false}");
                SettingsStore.CopyFromOldProductFolder(newFile);
                Assert.IsFalse(SettingsStore.Load(newFile, new RuleSet()).sound, "copied");
                Assert.IsTrue(File.Exists(oldFile), "the old file is kept");

                File.WriteAllText(oldFile, "{\"sound\":true,\"coordinates\":false}");
                SettingsStore.CopyFromOldProductFolder(newFile);
                Assert.IsTrue(SettingsStore.Load(newFile, new RuleSet()).coordinates, "an existing file is not overwritten");
            }
            finally { Directory.Delete(company, true); }
        }

        [Test]
        public void History_NewestFirst_KeepsTheLast100_LoadsTheGame()
        {
            string dir = Path.Combine(Path.GetTempPath(), "chanchess_history_" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var store = new GameHistoryStore(dir);
                var start = new System.DateTime(2026, 1, 1, 12, 0, 0);
                for (int i = 0; i < GameHistoryStore.Limit + 2; i++)
                {
                    var g = new GameRecord(new RuleSet());
                    g.Play(g.Match.LegalMoves.First(m => m.ToUci() == "e2e4"));
                    g.Finish(GameStatus.Draw(GameEndReason.DrawAgreement));
                    store.Save(Pgn.Write(g, new PgnInfo { White = "W" + i, Black = "B" }), start.AddMinutes(i));
                }

                var list = store.List();
                Assert.AreEqual(GameHistoryStore.Limit, list.Count, "the oldest games are dropped");
                Assert.AreEqual("W" + (GameHistoryStore.Limit + 1), list[0].Header.White, "newest first");
                Assert.AreEqual(1, store.Load(list[0]).Record.Turns.Count);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test]
        public void CorruptFile_FallsBackToDefaults()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            File.WriteAllText(_path, "{ this is not json");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Settings file is unreadable"));
            var s = SettingsStore.Load(_path, new RuleSet());
            Assert.AreEqual(0.5f, s.rules.UnderdogK);
        }
    }

    public class MiniGameRegistryTests
    {
        [Test]
        public void Registry_HasAllFourMiniGames_WithDistinctIds()
        {
            var registry = AssetDatabase.LoadAssetAtPath<MiniGameRegistry>("Assets/PawnStorm/Config/MiniGameRegistry.asset");
            Assert.IsNotNull(registry, "run Pawn Storm ▸ Setup Project Assets");
            var ids = registry.Resolvers().Select(r => r.Id).ToList();
            CollectionAssert.AreEquivalent(new[] { InstantResolver.IdValue, HideSeekResolver.IdValue, WheelResolver.IdValue, CardsResolver.IdValue }, ids);
            foreach (string id in ids) Assert.IsNotNull(registry.PrefabFor(id));
        }

        [Test]
        public void GameAssets_AreComplete()
        {
            var a = AssetDatabase.LoadAssetAtPath<GameAssets>("Assets/PawnStorm/Config/GameAssets.asset");
            Assert.IsNotNull(a);
            Assert.That(a.whitePieces.All(t => t != null) && a.blackPieces.All(t => t != null), "all 12 piece textures");
            Assert.IsNotNull(a.font);
            Assert.IsNotNull(a.styles);
            Assert.IsNotNull(a.rules);
            Assert.IsNotNull(a.miniGames);
        }
    }
}
