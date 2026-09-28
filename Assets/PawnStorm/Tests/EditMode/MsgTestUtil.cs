using System.Linq;
using PawnStorm.Core;

namespace PawnStorm.Core.Tests
{
    /// <summary>Flattens a <see cref="Msg"/> tree into one string (key + args) for StringAssert.Contains checks.</summary>
    static class MsgTestUtil
    {
        public static string Flat(Msg m) =>
            m == null ? "" : m.Key + " " + string.Join(" ", m.Args.Select(a => a is Msg nested ? Flat(nested) : a?.ToString()));
    }
}
