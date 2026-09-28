using System.Linq;

namespace PawnStorm.Core
{
    /// <summary>
    /// A user-facing text as a translation key plus arguments; the UI turns it into words in the current language.
    /// Arguments may be other <see cref="Msg"/>s (piece names, sides), numbers or plain strings (square names).
    /// </summary>
    public sealed class Msg
    {
        public readonly string Key;
        public readonly object[] Args;

        public Msg(string key, params object[] args)
        {
            Key = key;
            Args = args ?? System.Array.Empty<object>();
        }

        public override string ToString() => Args.Length == 0 ? Key : $"{Key}({string.Join(", ", Args.Select(a => a?.ToString()))})";
    }
}
