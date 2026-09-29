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
