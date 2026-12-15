// 태양계 둘러보기 웹판 시작: 나눈 파일을 받아 풀고, 천체 자료를 게임이 읽을 자리(/svdata)에 넣은 뒤 Unity를 켠다.
//   const g = await SolarVoyageWeb.start({ base, canvas, onProgress, onLeave })
(function () {
  const CACHE = "solar-voyage-";

  /** 실행할 수 있는지. 안 되면 이유. */
  async function check() {
    if (!navigator.gpu) return "이 브라우저는 WebGPU를 지원하지 않습니다. PC의 최신 Chrome이나 Edge로 열어 주세요.";
    if (!(await navigator.gpu.requestAdapter({ powerPreference: "high-performance" }))) return "이 컴퓨터의 그래픽카드로는 WebGPU를 쓸 수 없습니다.";
    if (!window.DecompressionStream) return "브라우저가 오래됐습니다. 최신 버전으로 업데이트해 주세요.";
    return null;
  }

  async function latest(base) {
    const r = await fetch(`${base}/latest.json`, { cache: "no-cache" });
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
    const names = Object.keys(info.files);
    const [framework, code, data, ...files] = await Promise.all([
      unpack(dir, info.framework, "text/javascript", cache, tick),
      unpack(dir, info.code, "application/wasm", cache, tick),
      unpack(dir, info.data, "application/octet-stream", cache, tick),
      ...names.map((n) => unpack(dir, info.files[n], "application/octet-stream", cache, tick)),
    ]);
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
    const leave = async () => {
      window.removeEventListener("keydown", keys, true);
      canvas.removeEventListener("contextmenu", menu);
      if (game) await game.Quit().catch(() => {});
      onLeave();
    };
    const full = () => {
      if (document.fullscreenElement) document.exitFullscreen();
      else document.documentElement.requestFullscreen().catch(() => {});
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
      showBanner: (msg, type) => console[type === "error" ? "error" : "warn"](msg),
      svLeave: leave,
      svFullscreen: full,
      preRun: [(m) => {
        m.FS_createPath("/", "svdata", true, true);
        names.forEach((n, i) => m.FS_createDataFile("/svdata", n, bytes[i], true, true, true));
        bytes.length = 0;
      }],
    }, (p) => onProgress({ step: "start", done: p, total: 1 }));
    urls.forEach((u) => URL.revokeObjectURL(u));
    return { version: info.version, instance: game, leave };
  }

  window.SolarVoyageWeb = { check, latest, start };
})();
