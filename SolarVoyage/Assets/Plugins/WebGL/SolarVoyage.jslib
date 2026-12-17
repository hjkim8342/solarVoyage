mergeInto(LibraryManager.library, {
  // 페이지(tools/web/play.js)가 넣어 둔 함수를 부른다
  SV_Leave: function () { if (Module.svLeave) Module.svLeave(); },
  SV_Fullscreen: function () { if (Module.svFullscreen) Module.svFullscreen(); },
  SV_Inset: function (i) { return Module.svInsets ? Module.svInsets()[i] : 0; },
  SV_PixelRatio: function () { return Module.devicePixelRatio || window.devicePixelRatio || 1; }
});
