(() => {
  const AD_KEYS = new Set(["adPlacements", "playerAds", "adSlots", "adBreakHeartbeatParams"]);
  const AD_RENDERERS = [
    "adSlotRenderer",
    "promotedSparklesWebRenderer",
    "promotedSparklesTextSearchRenderer",
    "displayAdRenderer",
    "inFeedAdLayoutRenderer",
    "statementBannerRenderer"
  ];

  function prune(obj) {
    if (!obj || typeof obj !== "object") return obj;
    if (Array.isArray(obj)) {
      for (let i = obj.length - 1; i >= 0; i--) {
        const item = obj[i];
        if (item && typeof item === "object") {
          const isAd = AD_RENDERERS.some(k => k in item || (item.richItemRenderer?.content && k in item.richItemRenderer.content));
          if (isAd) {
            obj.splice(i, 1);
            continue;
          }
          prune(item);
        }
      }
      return obj;
    }
    for (const key of Object.keys(obj)) {
      if (AD_KEYS.has(key)) {
        delete obj[key];
      } else if (obj[key] && typeof obj[key] === "object") {
        prune(obj[key]);
      }
    }
    return obj;
  }

  const origParse = JSON.parse;
  JSON.parse = function (...args) {
    return prune(origParse.apply(this, args));
  };

  const origJson = Response.prototype.json;
  Response.prototype.json = function (...args) {
    return origJson.apply(this, args).then(prune);
  };

  try {
    let cachedInitial = undefined;
    Object.defineProperty(window, "ytInitialPlayerResponse", {
      configurable: true,
      get() { return cachedInitial; },
      set(val) { cachedInitial = prune(val); }
    });
  } catch (_) {}

  const style = document.createElement("style");
  style.textContent = "ytd-ad-slot-renderer,ytd-in-feed-ad-layout-renderer,ytd-banner-promo-renderer,.ytp-ad-module,.video-ads{display:none!important;}";
  (document.head || document.documentElement).appendChild(style);
})();
