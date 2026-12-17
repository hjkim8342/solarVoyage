// 태양계 둘러보기 웹판 시작: 나눈 파일을 받아 풀고, 천체 자료를 게임이 읽을 자리(/svdata)에 넣은 뒤 Unity를 켠다.
//   const g = await SolarVoyageWeb.start({ base, canvas, onProgress, onLeave })
(function () {
  const CACHE = "solar-voyage-";

  // 폰 · 태블릿이면 가벼운 폰판을 쓴다 (아이패드는 맥이라고 알려서 손가락 수로 가른다). 컴퓨터에서 확인할 때는 주소에 ?mobile
  const phone = /iPhone|iPod|iPad|Android/i.test(navigator.userAgent) || (/Macintosh/.test(navigator.userAgent) && navigator.maxTouchPoints > 1)
    || new URLSearchParams(location.search).has("mobile");
  /** 홈 화면 아이콘으로 열었는지: 주소창 없이 화면을 다 쓴다. 이때는 브라우저 이름이 나오지 않는다. */
  const home = navigator.standalone === true || ["standalone", "fullscreen"].some((m) => matchMedia(`(display-mode: ${m})`).matches);
  const STEP = "solar-voyage-step";
  const remember = (step) => { try { if (phone) step ? localStorage.setItem(STEP, step) : localStorage.removeItem(STEP); } catch {} };
  /** 폰 브라우저는 메모리가 모자라면 아무 말 없이 페이지를 다시 연다. 지난번에 그렇게 꺼졌으면 어디까지 갔는지. */
  const crashedAt = (() => { try { return localStorage.getItem(STEP); } catch { return null; } })();
  remember(null);

  /** 쓸 수 없는 브라우저면 이유. 되는 것: 컴퓨터 · 안드로이드는 크로미움 계열(Chrome · Edge · Whale …), 아이폰 · 아이패드는 Chrome. */
  function blocked(ua = navigator.userAgent) {
    const apple = /iPhone|iPod|iPad/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1);
    const open = phone ? "Chrome 앱에서 이 주소를 열어 주세요." : "PC의 최신 Chrome이나 Edge로 열어 주세요.";
    if (/KAKAOTALK|NAVER\(|Instagram|FBAN|FBAV|Line\/|DaumApps|; wv\)|GSA\//i.test(ua)) return `앱 안에서 열린 화면에서는 할 수 없습니다. ${open}`;
    if (/Firefox|FxiOS/.test(ua)) return `Firefox에서는 할 수 없습니다. ${open}`;
    if (/SamsungBrowser/.test(ua)) return `삼성 인터넷에서는 할 수 없습니다. ${open}`;
    if (apple) return home || /CriOS/.test(ua) ? null : `${/EdgiOS|OPT\/|OPiOS|Whale|DuckDuckGo|Brave/.test(ua) ? "이 브라우저" : "Safari"}에서는 할 수 없습니다. ${open}`;
    if (!/Chrome\/|Chromium\//.test(ua)) return `${/Safari\//.test(ua) ? "Safari" : "이 브라우저"}에서는 할 수 없습니다. ${open}`;
    return null;
  }

  /** 실행할 수 있는지. 안 되면 이유. */
  async function check() {
    const no = blocked();
    if (no) return no;
    if (!navigator.gpu) return phone ? "이 폰에서는 할 수 없습니다. 아이폰은 iOS 26 이상, 안드로이드는 최신 Chrome이 필요합니다."
      : "이 브라우저는 WebGPU를 지원하지 않습니다. 최신 버전으로 업데이트해 주세요.";
    if (!window.DecompressionStream) return "브라우저가 오래됐습니다. 최신 버전으로 업데이트해 주세요.";
    const gpu = await navigator.gpu.requestAdapter({ powerPreference: "high-performance" }).catch(() => null);
    if (!gpu) return "이 기기의 그래픽카드로는 WebGPU를 쓸 수 없습니다.";
    // 텍스처를 이 형식으로 담아 두어서, 읽지 못하면 천체가 나오지 않는다
    if (!gpu.features.has(phone ? "texture-compression-astc" : "texture-compression-bc")) return "이 기기의 그래픽카드로는 할 수 없습니다 (텍스처 형식을 읽지 못합니다).";
    return null;
  }

  async function latest(base) {
    const r = await fetch(`${base}/latest${phone ? "-mobile" : ""}.json`, { cache: "no-cache" });
    if (!r.ok) throw new Error(`버전 정보를 받지 못했습니다 (${r.status})`);
    return r.json();
  }

  // 한 번 받은 것은 브라우저에 남겨 둔다 (저장 공간이 모자라면 그냥 매번 받는다)
  async function openCache(id) {
    try {
      for (const k of await caches.keys()) if (k.startsWith(CACHE) && k !== CACHE + id) await caches.delete(k);
      return await caches.open(CACHE + id);
    } catch { return null; }
  }

  async function part(url, cache, tick) {
    let hit = cache && (await cache.match(url).catch(() => null));
    if (hit) {
      const b = await hit.blob();
      tick(b.size);
      return b;
    }
    for (let attempt = 0; ; attempt++) {
      let got = 0;
      try {
        const r = await fetch(url);
        if (!r.ok) throw new Error(`${r.status}`);
        const chunks = [];
        const reader = r.body.getReader();
        for (;;) {
          const { done, value } = await reader.read();
          if (done) break;
          chunks.push(value);
          got += value.length;
          tick(value.length);
        }
        const blob = new Blob(chunks);
        if (cache) await cache.put(url, new Response(blob)).catch(() => {});
        return blob;
      } catch (e) {
        tick(-got);
        if (attempt >= 3) throw new Error(`파일을 받지 못했습니다 (${e.message})`);
        await new Promise((s) => setTimeout(s, 1000 * (attempt + 1)));
      }
    }
  }

  async function unpack(dir, file, type, cache, tick) {
    const blobs = [];
    for (const p of file.parts) blobs.push(await part(`${dir}/${p}`, cache, tick));
    const stream = new Blob(blobs).stream().pipeThrough(new DecompressionStream("gzip"));
    return new Response(stream, { headers: { "Content-Type": type } }).blob();
  }

  /**
   * 폰을 세로로 들고 있으면 게임을 90도 돌려 늘 가로로 보인다 (게임의 위쪽 = 폰의 오른쪽).
   * 아이폰 브라우저에는 전체 화면과 화면 방향 고정이 없어서 캔버스를 돌린다. 폰이 스스로 가로로 돌면 그대로 채운다.
   * Unity는 캔버스의 자리와 크기를 getBoundingClientRect로, 손가락은 clientX · Y로 읽는다. 둘 다 돌리기 전 값으로 바꿔 준다.
   */
  function landscape(canvas) {
    const set = (k, v) => canvas.style.setProperty(k, v, "important");
    const box = canvas.parentElement || document.body;
    let turned = false, w = 0, h = 0;
    const fit = () => {
      const r = box.getBoundingClientRect();
      turned = r.height > r.width;
      [w, h] = turned ? [r.height, r.width] : [r.width, r.height];
      set("position", "absolute"); set("left", "0"); set("top", "0"); set("max-width", "none");
      set("width", `${w}px`); set("height", `${h}px`);
      set("transform-origin", "0 0");
      set("transform", turned ? `translateX(${h}px) rotate(90deg)` : "none");
    };
    fit();
    const watch = new ResizeObserver(fit);
    watch.observe(box);
    canvas.getBoundingClientRect = () => new DOMRect(0, 0, w, h);
    const made = new WeakSet();
    const turn = (e) => {
      if (!turned || made.has(e)) return;
      e.stopImmediatePropagation();
      if (e.cancelable) e.preventDefault();
      const o = box.getBoundingClientRect();
      const all = (list) => [...list].map((t) => {
        const x = t.clientY - o.top, y = h - (t.clientX - o.left);
        return new Touch({ identifier: t.identifier, target: canvas, clientX: x, clientY: y, pageX: x, pageY: y, screenX: x, screenY: y });
      });
      const copy = new TouchEvent(e.type, { bubbles: true, cancelable: true, touches: all(e.touches), targetTouches: all(e.targetTouches), changedTouches: all(e.changedTouches) });
      made.add(copy);
      canvas.dispatchEvent(copy);
    };
    const kinds = ["touchstart", "touchmove", "touchend", "touchcancel"];
    for (const k of kinds) canvas.addEventListener(k, turn, { capture: true, passive: false });
    // 노치 · 둥근 모서리 · 아래 막대에 가리는 너비: 게임에서 본 왼쪽 · 위 · 오른쪽 · 아래 (CSS 픽셀)
    const probe = document.createElement("div");
    probe.style.cssText = "position:fixed;visibility:hidden;pointer-events:none;padding:env(safe-area-inset-top) env(safe-area-inset-right) env(safe-area-inset-bottom) env(safe-area-inset-left)";
    box.appendChild(probe);
    const insets = () => {
      const s = getComputedStyle(probe), [t, r, b, l] = [s.paddingTop, s.paddingRight, s.paddingBottom, s.paddingLeft].map((v) => parseFloat(v) || 0);
      return turned ? [t, r, b, l] : [l, t, r, b];
    };
    const stop = () => {
      probe.remove();
      watch.disconnect();
      for (const k of kinds) canvas.removeEventListener(k, turn, true);
    };
    return { insets, stop };
  }

  function script(src) {
    return new Promise((ok, no) => {
      const s = document.createElement("script");
      s.src = src;
      s.onload = () => ok(s);
      s.onerror = () => no(new Error("게임을 불러오지 못했습니다"));
      document.body.appendChild(s);
    });
  }

  async function start({ base, canvas, onProgress = () => {}, onLeave = () => {} }) {
    const why = await check();
    if (why) throw new Error(why);
    const info = await latest(base);
    const dir = `${base}/${info.dir}`;
    const cache = await openCache(info.dir);
    let got = 0;
    const tick = (n) => { got += n; onProgress({ step: "download", done: got, total: info.size }); };
    tick(0);
    remember("받는 중");
    const names = Object.keys(info.files);
    const [framework, code, data, ...files] = await Promise.all([
      unpack(dir, info.framework, "text/javascript", cache, tick),
      unpack(dir, info.code, "application/wasm", cache, tick),
      unpack(dir, info.data, "application/octet-stream", cache, tick),
      ...names.map((n) => unpack(dir, info.files[n], "application/octet-stream", cache, tick)),
    ]);
    remember("켜는 중");
    onProgress({ step: "start", done: 0, total: 1 });
    const bytes = await Promise.all(files.map(async (b) => new Uint8Array(await b.arrayBuffer())));
    await script(`${dir}/${info.loader}`);

    const urls = [framework, code, data].map((b) => URL.createObjectURL(b));
    let game = null;
    // 게임 키가 브라우저 기능(빠른 찾기, 스크롤 등)으로 새지 않게. Ctrl · Cmd · Alt 조합은 브라우저에 남긴다.
    const keys = (e) => {
      if (e.ctrlKey || e.metaKey || e.altKey || e.key === "Escape") return;
      e.preventDefault();
      if (e.code === "Enter" && !e.repeat) full(); // 브라우저는 키를 누른 바로 그때만 전체 화면을 허락한다
    };
    const menu = (e) => e.preventDefault();
    if (phone) {
      // 화면을 끌거나 길게 눌러도 페이지가 움직이거나 글자가 골라지지 않게
      for (const [k, v] of [["touch-action", "none"], ["user-select", "none"], ["-webkit-user-select", "none"], ["-webkit-touch-callout", "none"]])
        canvas.style.setProperty(k, v);
      canvas.addEventListener("touchmove", menu, { passive: false });
      document.addEventListener("gesturestart", menu);
    }
    const screen = phone ? landscape(canvas) : null;
    const leave = async () => {
      remember(null);
      window.removeEventListener("keydown", keys, true);
      canvas.removeEventListener("contextmenu", menu);
      screen?.stop();
      if (game) await game.Quit().catch(() => {});
      onLeave();
    };
    const full = () => {
      if (document.fullscreenElement) document.exitFullscreen();
      else document.documentElement.requestFullscreen?.().catch(() => {});
      canvas.focus();
    };
    window.addEventListener("keydown", keys, true);
    canvas.addEventListener("contextmenu", menu);
    game = await window.createUnityInstance(canvas, {
      frameworkUrl: urls[0],
      codeUrl: urls[1],
      dataUrl: urls[2],
      streamingAssetsUrl: `${dir}/StreamingAssets`,
      companyName: "hjkim",
      productName: "SolarVoyage",
      productVersion: info.version,
      autoSyncPersistentDataPath: true,
      ...(phone ? { devicePixelRatio: Math.min(window.devicePixelRatio || 1, 2) } : {}), // 폰은 화면이 촘촘해 2배면 충분하다
      showBanner: (msg, type) => console[type === "error" ? "error" : "warn"](msg),
      svLeave: leave,
      svFullscreen: full,
      svInsets: () => screen?.insets() ?? [0, 0, 0, 0],
      preRun: [(m) => {
        m.FS_createPath("/", "svdata", true, true);
        names.forEach((n, i) => m.FS_createDataFile("/svdata", n, bytes[i], true, true, true));
        bytes.length = 0;
      }],
    }, (p) => onProgress({ step: "start", done: p, total: 1 }));
    urls.forEach((u) => URL.revokeObjectURL(u));
    remember("하는 중");
    window.addEventListener("pagehide", () => remember(null)); // 스스로 나간 것은 꺼진 것이 아니다
    return { version: info.version, instance: game, leave };
  }

  window.SolarVoyageWeb = { check, blocked, latest, start, phone, home, crashedAt };
})();
