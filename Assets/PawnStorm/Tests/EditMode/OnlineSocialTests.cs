using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace PawnStorm.Core.Tests
{
    /// <summary>Chat, reactions and the rematch handshake between a host and a guest (<see cref="OnlineSocial"/>).</summary>
    public class OnlineSocialTests
    {
        /// <summary>Two ends wired through the wire format; messages wait in a queue until <see cref="Flush"/>.</summary>
        sealed class Pair
        {
            public readonly OnlineSocial Host, Guest;
            public bool Connected = true;
            public bool HostOver = true, GuestOver = true;
            public int Agreed;
            readonly Queue<(bool toGuest, string json)> _wire = new Queue<(bool, string)>();

            public Pair()
            {
                Host = new OnlineSocial(m => Put(true, m));
                Guest = new OnlineSocial(m => Put(false, m));
                Host.RematchAgreed += () => Agreed++;
                Guest.RematchAgreed += () => Assert.Fail("only the host starts a rematch");
            }

            bool Put(bool toGuest, SocialMessage m)
            {
                if (!Connected) return false;
                _wire.Enqueue((toGuest, JsonUtility.ToJson(m)));
                return true;
            }

            public void Flush()
            {
                while (_wire.Count > 0)
                {
                    var (toGuest, json) = _wire.Dequeue();
                    var m = JsonUtility.FromJson<SocialMessage>(json);
                    if (toGuest) Guest.Receive(m, Side.White, isHost: false, GuestOver);
                    else Host.Receive(m, Side.Black, isHost: true, HostOver);
                }
            }
        }

        [Test]
        public void Chat_ReachesTheOtherSide_Cleaned()
        {
            var p = new Pair();
            ChatLine mine = p.Host.Say(Side.White, "  hi\nthere  ");
            p.Flush();
            Assert.AreEqual("hi there", mine.Text);
            Assert.AreEqual(1, p.Guest.Lines.Count);
            Assert.AreEqual("hi there", p.Guest.Lines[0].Text);
            Assert.AreEqual(Side.White, p.Guest.Lines[0].Side);
            Assert.IsNull(p.Guest.Lines[0].Reaction);
        }

        [Test]
        public void Chat_EmptyOrTooLong()
        {
            var p = new Pair();
            Assert.IsNull(p.Host.Say(Side.White, "   "));
            ChatLine longLine = p.Host.Say(Side.White, new string('x', OnlineSocial.MaxChars + 50));
            Assert.AreEqual(OnlineSocial.MaxChars, longLine.Text.Length);
        }

        [Test]
        public void Chat_NotConnected_NothingAdded()
        {
            var p = new Pair { Connected = false };
            Assert.IsNull(p.Guest.Say(Side.Black, "hello"));
            Assert.IsNull(p.Guest.React(Side.Black, Reaction.Laugh));
            Assert.AreEqual(0, p.Guest.Lines.Count);
        }

        [Test]
        public void Reaction_ReachesTheOtherSide_UnknownIgnored()
        {
            var p = new Pair();
            p.Guest.React(Side.Black, Reaction.NoBrain);
            p.Flush();
            Assert.AreEqual(Reaction.NoBrain, p.Host.Lines[0].Reaction);
            Assert.AreEqual(Side.Black, p.Host.Lines[0].Side);
            p.Host.Receive(new SocialMessage { Kind = SocialKind.Chat, Reaction = 99 }, Side.Black, true, true);
            Assert.AreEqual(1, p.Host.Lines.Count);
        }

        [Test]
        public void Rematch_GuestAsks_HostAccepts_HostStarts()
        {
            var p = new Pair();
            Assert.IsTrue(p.Guest.RequestRematch(isHost: false, canStart: p.GuestOver));
            Assert.IsTrue(p.Guest.RematchSent);
            p.Flush();
            Assert.IsTrue(p.Host.RematchAsked);
            Assert.AreEqual(0, p.Agreed);
            p.Host.RequestRematch(isHost: true, canStart: p.HostOver);
            Assert.AreEqual(1, p.Agreed);
            Assert.IsFalse(p.Host.RematchAsked);
        }

        [Test]
        public void Rematch_HostAsks_GuestAccepts_HostStarts()
        {
            var p = new Pair();
            p.Host.RequestRematch(isHost: true, canStart: true);
            p.Flush();
            Assert.IsTrue(p.Guest.RematchAsked);
            p.Guest.RequestRematch(isHost: false, canStart: true); // the guest's yes is an offer of its own
            p.Flush();
            Assert.AreEqual(1, p.Agreed);
            Assert.IsFalse(p.Host.RematchSent);
        }

        [Test]
        public void Rematch_BothAskAtOnce_StartsOnce()
        {
            var p = new Pair();
            p.Host.RequestRematch(true, true);
            p.Guest.RequestRematch(false, true);
            p.Flush();
            Assert.AreEqual(1, p.Agreed);
            Assert.IsFalse(p.Guest.RematchAsked, "the guest is not asked again: the host starts the game");
        }

        [Test]
        public void Rematch_Declined()
        {
            var p = new Pair();
            int declined = 0;
            p.Host.RematchDeclined += () => declined++;
            p.Host.RequestRematch(true, true);
            p.Flush();
            p.Guest.DeclineRematch();
            p.Flush();
            Assert.AreEqual(1, declined);
            Assert.IsFalse(p.Host.RematchSent);
            Assert.IsFalse(p.Guest.RematchAsked);
            Assert.AreEqual(0, p.Agreed);
        }

        [Test]
        public void Rematch_HostIgnoresAnOfferWhileItsGameRuns()
        {
            var p = new Pair { HostOver = false };
            p.Guest.RequestRematch(false, true);
            p.Flush();
            Assert.IsFalse(p.Host.RematchAsked);
            Assert.IsFalse(p.Host.RequestRematch(true, canStart: false));
            Assert.AreEqual(0, p.Agreed);
        }

        [Test]
        public void Rematch_GuestStillReplayingTheEnd_KeepsTheOfferAndCanAccept()
        {
            var p = new Pair { GuestOver = false };
            p.Host.RequestRematch(true, true);
            p.Flush();
            Assert.IsTrue(p.Guest.RematchAsked);
            Assert.IsTrue(p.Guest.RequestRematch(false, canStart: false));
            p.Flush();
            Assert.AreEqual(1, p.Agreed);
        }

        [Test]
        public void Chat_LinesKeepAuthorAndName()
        {
            var p = new Pair();
            p.Host.NameOf = s => s == Side.White ? "Ann" : "Bob";
            p.Guest.NameOf = s => s == Side.White ? "Ann" : "Bob";
            p.Guest.Say(Side.Black, "gg");
            p.Flush();
            Assert.IsTrue(p.Guest.Lines[0].Mine);
            Assert.IsFalse(p.Host.Lines[0].Mine);
            Assert.AreEqual("Bob", p.Host.Lines[0].Name);
            p.Host.NameOf = s => s == Side.White ? "Bob" : "Ann"; // rematch: colours swapped
            Assert.AreEqual("Bob", p.Host.Lines[0].Name, "an old line keeps its author");
        }

        [Test]
        public void Rematch_ResetVoidsRequests()
        {
            var p = new Pair();
            p.Host.RequestRematch(true, true);
            p.Flush();
            p.Host.ResetRematch();
            p.Guest.ResetRematch();
            Assert.IsFalse(p.Host.RematchSent);
            Assert.IsFalse(p.Guest.RematchAsked);
        }
    }
}
