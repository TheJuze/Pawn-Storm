using PawnStorm.Core;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Every asset the runtime needs, in one place (created by Pawn Storm ▸ Setup).</summary>
    [CreateAssetMenu(menuName = "Pawn Storm/Game Assets", fileName = "GameAssets")]
    public sealed class GameAssets : ScriptableObject
    {
        [Tooltip("Pawn, Knight, Bishop, Rook, Queen, King")]
        public Texture2D[] whitePieces = new Texture2D[6];
        [Tooltip("Pawn, Knight, Bishop, Rook, Queen, King")]
        public Texture2D[] blackPieces = new Texture2D[6];
        public FontAsset font;
        public FontAsset boldFont;
        public StyleSheet styles;
        [Header("Screen layouts (edit in UI Builder)")]
        public VisualTreeAsset welcomeScreen;
        public VisualTreeAsset mainMenuScreen;
        public VisualTreeAsset settingsScreen;
        public VisualTreeAsset historyScreen;
        public RulesConfig rules;
        public MiniGameRegistry miniGames;
        [Header("Online")]
        [Tooltip("Page where the game is published (play.unity.com...); goes into the Share text. Empty = the code only.")]
        public string playUrl = "";

        public Texture2D Piece(PieceType type, Side side)
        {
            if (type == PieceType.None) return null;
            Texture2D[] set = side == Side.White ? whitePieces : blackPieces;
            return set[(int)type - 1];
        }
    }
}
