using System;
using UnityEngine;
using UnityEngine.UIElements;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace PawnStorm.Game
{
    /// <summary>
    /// Copy and Share buttons for a text (an online game's join code). In a browser both go through WebShare.jslib:
    /// GUIUtility.systemCopyBuffer only reaches the system clipboard on desktop, and the browser allows clipboard and
    /// share only within a real click, which Unity's own input loop is not (see the .jslib).
    /// </summary>
    public static class WebShare
    {
        public enum Result { Failed = 0, Copied = 1, Shared = 2, Cancelled = 3 }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int PS_CanShare();
        [DllImport("__Internal")] static extern void PS_ArmShare(string text, int share, Action<int> callback);

        static Action<Result> _pending;

        [AOT.MonoPInvokeCallback(typeof(Action<int>))]
        static void OnDone(int code)
        {
            Action<Result> pending = _pending;
            _pending = null;
            pending?.Invoke((Result)code);
        }

        /// <summary>The browser has a share sheet and the page may use it.</summary>
        public static bool CanShare => PS_CanShare() != 0;
#else
        public static bool CanShare => false;
#endif

        /// <summary>
        /// Makes <paramref name="button"/> copy (or share) the text <paramref name="text"/> returns at the moment of the click,
        /// then calls <paramref name="done"/>.
        /// </summary>
        public static void Bind(Button button, Func<string> text, bool share, Action<Result> done)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            // Armed on pointer-down; the browser's own pointer-up that follows runs the copy/share in a user gesture.
            button.RegisterCallback<PointerDownEvent>(_ =>
            {
                _pending = done;
                PS_ArmShare(text(), share ? 1 : 0, OnDone);
            }, TrickleDown.TrickleDown);
#else
            button.clicked += () =>
            {
                GUIUtility.systemCopyBuffer = text();
                done(Result.Copied);
            };
#endif
        }
    }
}
