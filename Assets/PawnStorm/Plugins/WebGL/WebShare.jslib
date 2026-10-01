// Copy / share from a WebGL build. Browsers allow both only inside a user gesture, but Unity handles input a frame
// later, outside the browser's event handler. So C# "arms" the action on pointer-down and the copy/share itself runs
// in the next real pointerup event on the page. Result codes: 0 failed, 1 copied, 2 shared, 3 share cancelled.
mergeInto(LibraryManager.library, {
  PS_CanShare: function () {
    if (typeof navigator.share !== "function") return 0;
    // Inside an iframe (play.unity.com) sharing needs allow="web-share"; Chromium can tell, other browsers try.
    var policy = document.permissionsPolicy || document.featurePolicy;
    if (policy && typeof policy.allowsFeature === "function" && !policy.allowsFeature("web-share")) return 0;
    return 1;
  },

  PS_ArmShare: function (textPtr, share, callback) {
    var text = UTF8ToString(textPtr);
    var done = function (code) { {{{ makeDynCall('vi', 'callback') }}}(code); };

    // execCommand works in iframes without the clipboard permission; the async API is the fallback.
    var copyNow = function () {
      var active = document.activeElement;
      var area = document.createElement("textarea");
      area.value = text;
      area.setAttribute("readonly", "");
      area.style.position = "fixed";
      area.style.opacity = "0";
      document.body.appendChild(area);
      area.select();
      var ok = false;
      try { ok = document.execCommand("copy"); } catch (e) { ok = false; }
      document.body.removeChild(area);
      if (active && active.focus) active.focus();
      if (ok) { done(1); return; }
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).then(function () { done(1); }, function () { done(0); });
      } else {
        done(0);
      }
    };

    var handler = function () {
      document.removeEventListener("pointerup", handler, true);
      if (share && typeof navigator.share === "function") {
        navigator.share({ text: text }).then(function () { done(2); }, function (e) {
          if (e && e.name === "AbortError") done(3); else copyNow();
        });
      } else {
        copyNow();
      }
    };
    document.addEventListener("pointerup", handler, true);
  },
});
