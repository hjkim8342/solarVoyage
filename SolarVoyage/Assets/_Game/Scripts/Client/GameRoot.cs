using System.Collections.Generic;
using System.IO;
using SolarVoyage.Client.Audio;
using SolarVoyage.Client.Render;
using SolarVoyage.Client.Ui;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
using SolarVoyage.Core.Time;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SolarVoyage.Client
{
    /// <summary>
    /// 게임 한 판: 데이터 읽기 → 매 프레임 (입력 → 시간 → 천체 위치 → 우주선 → 카메라 → 그리기).
    /// 위치는 모두 double(m)로 계산하고, 그릴 때만 카메라 기준 float로 바꾼다 (floating origin, 카메라 = 원점).
    /// </summary>
    public sealed class GameRoot : MonoBehaviour
    {
        public static GameRoot Instance { get; private set; }

        public SolarSystem System { get; private set; }
        public GameClock Clock { get; private set; }
        public ShipFlight Ship { get; private set; }
        public CameraRig Rig { get; } = new();
        public Camera Cam { get; private set; }
        public List<BodyView> Views { get; } = new();
        public AsteroidView Asteroids { get; private set; }
        /// <summary>이름 있는 소천체 (클릭으로 고를 수 있는 것).</summary>
        public MinorCatalog Catalog { get; private set; }
        /// <summary>혜성 (목록에서 고른다).</summary>
        public CometCatalog Comets { get; private set; }
        /// <summary>
        /// 표시 켬: 궤도선 · 표시용 점(작은 천체도 몇 픽셀로 보이게). 끔 = 실제 크기: 선 · 점 없이
        /// 천체를 실제 크기로만 그린다 (멀리서는 행성도 거의 안 보이고, 위성 · 소행성은 사라진다). T.
        /// </summary>
        public bool Overlay { get; set; } = true;
        /// <summary>
        /// 천체 이름표 (표시와 따로 켜고 끈다). 켜면 태양 · 행성은 아무리 멀어도 늘 나오고 (겹치면 아래로 비켜 쌓는다),
        /// 나머지는 멀거나 겹치면 생략한다.
        /// </summary>
        public bool Labels { get; set; } = true;

        public void CmdToggleOverlay(bool? on = null)
        {
            Overlay = on ?? !Overlay;
            Notices.Show(Overlay ? "표시 켬 — 궤도선 · 점" : "실제 크기 — 궤도선 · 표시용 점 없음");
        }

        /// <summary>N · 이름표 버튼.</summary>
        public void CmdToggleLabels(bool? on = null)
        {
            Labels = on ?? !Labels;
            Notices.Show(Labels ? "이름표 켬" : "이름표 끔");
        }

        /// <summary>Y: 조종석 시점 (기수 끝에서 정면, 우주선은 숨김) ↔ 하던 시점.</summary>
        public void CmdCockpit()
        {
            Rig.ToggleCockpit(FocusRotation, FocusPosition, Selection.Body);
            Notices.Show(Rig.Cockpit ? "조종석 시점 — 드래그로 둘러보기, Y로 돌아가기" : Rig.ModeName);
        }
        /// <summary>F12: 화면 UI를 모두 숨긴다 (우주만 전체 화면으로). Esc · F1을 누르면 다시 보인다.</summary>
        public bool UiHidden { get; set; }
        public bool ListOpen { get; set; }
        public bool HelpOpen { get; set; }
        public bool MenuOpen { get; set; }
        /// <summary>메뉴 안의 설정 화면 (소리 크기).</summary>
        public bool SettingsOpen { get; set; }
        public GameAudio Sound { get; private set; }
        public ProbeCatalog Probes { get; private set; }
        /// <summary>실제 탐사선 재현 중이면 그것, 아니면 null.</summary>
        public ProbeReplay Replay { get; private set; }
        /// <summary>탐사선 목록 (재현 중에는 사건 목록) 창. P.</summary>
        public bool ProbesOpen { get; set; }
        /// <summary>궤도 계산 (O).</summary>
        public FlightPlan Plan { get; private set; }
        public bool PlanOpen { get; set; }
        /// <summary>공격 (C 창 · Z 발사).</summary>
        public Weapons Weapons { get; private set; }
        public bool AttackOpen { get; set; }
        /// <summary>공격 창의 발사 단추를 누르고 있는 동안.</summary>
        public bool FireButton { get; set; }
        public ImpactView Impacts { get; private set; }
        public Transform World => _world;
        /// <summary>화면의 중심: 내 우주선, 재현 중에는 탐사선.</summary>
        public Vec3d FocusPosition => Replay?.Position ?? Ship.Position;
        public Quaternion FocusRotation => Replay?.Rotation ?? Ship.Rotation;

        /// <summary>탐사선 재현 시작 (다른 탐사선을 보던 중이면 바로 바꾼다).</summary>
        public void StartReplay(Probe p)
        {
            EndReplay();
            System.Impacts.SetSuspended(true); // 과거의 일이다: 모든 천체가 멀쩡하다
            Replay = new ProbeReplay(this, p);
            ProbesOpen = true;
            ListOpen = PlanOpen = AttackOpen = false;
        }

        public void ExitReplay()
        {
            if (Replay == null)
                return;
            EndReplay();
            Notices.Show("재현 끝 — 원래 시각으로 돌아왔습니다");
        }

        private void EndReplay()
        {
            var r = Replay;
            if (r == null)
                return;
            Replay = null;
            System.Impacts.SetSuspended(false);
            r.Exit();
            Ship.Step(default, 0f, 0, System);
        }

        /// <summary>id로 천체를 찾는다. 목록에만 있는 소행성 · 혜성이면 천체로 만든다.</summary>
        public Body FindOrAdd(string id)
        {
            var b = System.Find(id);
            if (b != null)
                return b;
            for (var i = 0; id.StartsWith("mp_") && i < Catalog.Count; i++)
                if (Catalog.Id(i) == id)
                    b = System.Materialize(Catalog, i);
            for (var i = 0; id.StartsWith("comet_") && i < Comets.Count; i++)
                if (Comets.Id(i) == id)
                    b = System.MaterializeComet(Comets, i);
            if (b != null)
                AddView(b);
            return b;
        }
        /// <summary>F로 도착한 뒤 선회를 밝게 보여 주는 끝 시각 (현실 시간).</summary>
        public float ArrivalHighlightUntil { get; private set; }
        public float Fps { get; private set; }
        public bool Ready { get; private set; }

        /// <summary>테스트 · 화면 캡처용: 입력을 읽지 않는다.</summary>
        public bool InputDisabled { get; set; }

        private readonly Dictionary<Body, BodyView> _viewOf = new();
        private SkyView _sky;
        private DotsView _dots;
        private OrbitLines _orbits;
        private ShipView _shipView;

        /// <summary>우주선이 화면에 그려지는지 (조종석 시점에서는 숨긴다).</summary>
        public bool ShipVisible => _shipView != null && _shipView.Root.gameObject.activeSelf;
        private Light _sunLight;
        private Transform _world;
        private Vector2 _pressPos;
        private bool _leftPressed, _dragging;
        private float _fpsAccum;
        private int _fpsFrames;
        private bool _fireButtonWas;

        /// <summary>그리는 화면 높이 (화면 캡처 중이면 그 텍스처 높이).</summary>
        public float ViewHeight => Cam != null && Cam.targetTexture != null ? Cam.targetTexture.height : Screen.height;

        public BodyView ViewOf(Body b) => b != null && _viewOf.TryGetValue(b, out var v) ? v : null;

        private void Awake()
        {
            Instance = this;
            Application.targetFrameRate = Platform.Web ? -1 : 120; // 웹은 브라우저가 그릴 때마다
            Cam = Camera.main;
            if (Cam == null)
            {
                Cam = new GameObject("Main Camera") { tag = "MainCamera" }.AddComponent<Camera>();
            }
            SetupCamera();
            SetupPostProcessing();

            var dataDir = Platform.DataDir;
            System = SolarSystem.Build(File.ReadAllText(Path.Combine(dataDir, "satellites.json")),
                File.ReadAllText(Path.Combine(dataDir, "minor_named.json")),
                PreciseEphemeris.Load(Path.Combine(dataDir, "ephemeris.bin")));
            Clock = GameClock.Now();
            System.Update(Clock.Seconds);

            _world = new GameObject("World").transform;
            foreach (var b in System.Bodies)
                AddView(b);
            Catalog = MinorCatalog.Load(Path.Combine(dataDir, "minor_catalog.bin"));
            Probes = ProbeCatalog.Load(dataDir);
            Comets = CometCatalog.Load(Path.Combine(dataDir, "comet_catalog.bin"));
            _sky = new SkyView(dataDir);
            Asteroids = new AsteroidView(dataDir);
            foreach (var b in System.Bodies)
                if (b.IsMinor)
                    Asteroids.Hide(b);
            _dots = new DotsView();
            _orbits = new OrbitLines();
            _shipView = new ShipView(_world);
            Sound = new GameAudio(Cam);
            _sunLight = FindFirstObjectByType<Light>();
            if (_sunLight == null)
                _sunLight = new GameObject("Sun Light").AddComponent<Light>();
            _sunLight.type = LightType.Directional;
            _sunLight.shadows = LightShadows.None;

            Plan = new FlightPlan(this);
            SpawnAtEarth();
            Weapons = new Weapons(this);
            Impacts = new ImpactView(this);
            if (FindFirstObjectByType<UiRoot>() == null)
                new GameObject("UI").AddComponent<UiRoot>();
            Ready = true;
        }

        private void OnDestroy()
        {
            Asteroids?.Dispose();
            if (Instance == this)
                Instance = null;
        }

        private void SetupCamera()
        {
            Cam.transform.position = Vector3.zero;
            Cam.fieldOfView = 55f;
            Cam.eventMask = 0; // 마우스 이벤트 레이캐스트 끔 (아주 먼 그리기 범위에서 오류가 나고, 선택은 직접 한다)
            Cam.clearFlags = CameraClearFlags.SolidColor;
            Cam.backgroundColor = Color.black;
            Cam.allowHDR = true;
            Cam.allowMSAA = false;
            var data = Cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = Platform.Mobile ? AntialiasingQuality.Medium : AntialiasingQuality.High;
            data.renderShadows = false;
        }

        private void SetupPostProcessing()
        {
            var go = new GameObject("Post Processing");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            // 화면에 덧씌우는 효과(빛 번짐, 가장자리 어둡게)는 쓰지 않는다: 고개를 돌리면 티가 난다
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.ACES);
            var color = profile.Add<ColorAdjustments>(true);
            color.postExposure.Override(0.35f);
            color.contrast.Override(8f);
            color.saturation.Override(6f);
            volume.profile = profile;
        }

        /// <summary>시작: 지구 둘레를 선회 (반지름 3배, 낮과 밤의 경계가 보이는 쪽).</summary>
        private void SpawnAtEarth()
        {
            var earth = System.Find("earth");
            var toSun = (System.Sun.Position - earth.Position).Normalized;
            var side = Vec3d.Cross(Vec3d.Up, toSun).Normalized;
            var dir = (toSun * 0.5 + side * 0.85).Normalized;
            var start = earth.Position + dir * ShipFlight.StopDistance(earth);
            Ship = new ShipFlight(start, Quaternion.LookRotation(side.ToVector3(), Vector3.up))
            {
                // 갈 수 있는 끝: 목록의 어떤 천체 · 혜성이든 언제 가도 닿게 (가장 먼 원일점까지)
                BoundaryRadius = WorldTuning.BoundaryFor(global::System.Math.Max(Catalog.FarthestAphelion(), Comets.FarthestAphelion())),
            };
            Ship.Notice += Notices.Show;
            Ship.Arrived += _ => ArrivalHighlightUntil = Time.unscaledTime + 12f;
            Selection.Select(earth);
            Ship.StartOrbitAt(earth);
            Ship.Step(default, 0f, 0, System);
            LookAt(earth);
        }

        /// <summary>
        /// 메뉴의 「전체 복구」: 게임을 처음 켠 것처럼. 부서진 천체를 되살리고, 시각은 지금 현실 시각 · 1배속,
        /// 우주선은 지구 둘레 선회, 시점 · 표시 · 창도 처음대로. 소리 크기 설정은 게임을 다시 켜도 남는 것이라 그대로 둔다.
        /// </summary>
        public void ResetAll()
        {
            EndReplay();
            System.Impacts.RestoreAll();
            Sound.StopAttack();
            Weapons.Reset();
            Plan.Cancel();
            Plan = new FlightPlan(this);
            Clock.WarpReset();
            Clock.Paused = false;
            Clock.StopAt = double.PositiveInfinity;
            Clock.JumpTo(GameClock.FromDateTime(global::System.DateTime.UtcNow));
            System.Update(Clock.Seconds);
            Rig.SetMode(ViewMode.Free, Quaternion.identity, Vec3d.Zero, null);
            Rig.Zoom = Rig.PivotZoom = 1f;
            Rig.Snap();
            SpawnAtEarth();
            ArrivalHighlightUntil = 0;
            Overlay = Labels = true;
            UiHidden = ListOpen = HelpOpen = MenuOpen = SettingsOpen = ProbesOpen = PlanOpen = AttackOpen = FireButton = false;
            if (UiRoot.Instance != null)
                UiRoot.Instance.CollapseList();
            Notices.Show("전체 복구 — 처음 상태로 돌아왔습니다");
        }

        /// <summary>자유 시점 카메라가 이 천체 쪽을 보게.</summary>
        public void LookAt(Body b)
        {
            if (Rig.Mode != ViewMode.Free)
                return;
            var d = (b.Position - Ship.Position).Normalized;
            Rig.Orbit = new Vector2(Mathf.Clamp(-(float)(global::System.Math.Asin(d.y) * Units.RadToDeg) + 8f, -85f, 85f),
                (float)(global::System.Math.Atan2(d.x, d.z) * Units.RadToDeg));
        }

        // ── 명령 (키 · 버튼 · 목록이 같이 쓴다) ─────────────────────

        // F · G · T · X는 하던 일을 바로 멈추고 새 명령을 한다. 같은 대상에 같은 명령을 다시 누르면 끈다.
        public void CmdApproach() => Ship.ToggleApproach(Selection.Body, Selection.Belt);

        public void CmdOrbit()
        {
            if (Selection.Body != null || Ship.Autopilot == AutopilotMode.Orbit)
                Ship.ToggleOrbit(Selection.Body);
        }

        /// <summary>X 버튼: 제자리 정지.</summary>
        public void CmdStop() => Ship.StopHere(System);

        public void CmdChaseView()
        {
            var wanted = Rig.Mode == ViewMode.Free;
            Rig.NextMode(FocusRotation, FocusPosition, Selection.Body);
            Notices.Show(Rig.Mode == ViewMode.Selected ? $"선택 시점 — {Selection.Body.Name} 둘레"
                : wanted ? "고정 시점 (선택 시점은 천체를 고른 뒤에)" : Rig.ModeName);
        }

        /// <summary>M: 천체 목록. 탐사선 창과 같은 자리라 하나만 연다.</summary>
        public void CmdList()
        {
            ListOpen = !ListOpen;
            if (ListOpen) ProbesOpen = PlanOpen = AttackOpen = false;
        }

        /// <summary>P: 탐사선 목록 · 사건 목록.</summary>
        public void CmdProbes()
        {
            ProbesOpen = !ProbesOpen;
            if (ProbesOpen) ListOpen = PlanOpen = AttackOpen = false;
        }

        /// <summary>O: 궤도 계산 창 (궤도 비행 중에는 날아가는 길의 정보). 왼쪽 창은 하나만 연다.</summary>
        public void CmdPlan()
        {
            if (Replay != null)
                return;
            PlanOpen = !PlanOpen;
            if (!PlanOpen)
                return;
            ListOpen = ProbesOpen = AttackOpen = false;
            if (Selection.Body == null && Ship.Autopilot != AutopilotMode.Route)
                Notices.Show("갈 천체를 고르면 길을 계산합니다");
        }

        /// <summary>C: 공격 창.</summary>
        public void CmdAttack()
        {
            if (Replay != null)
                return;
            AttackOpen = !AttackOpen;
            if (AttackOpen)
                ListOpen = ProbesOpen = PlanOpen = false;
        }

        /// <summary>J: 중력 비행 켜기 / 끄기.</summary>
        public void CmdGravity()
        {
            if (Replay != null)
                return;
            Ship.SetGravity(!Ship.Gravity, System);
            Notices.Show(!Ship.Gravity ? "중력 비행 끔 — 곧게 날아간다"
                : Ship.Autopilot != AutopilotMode.None ? "중력 비행 켬 — 자동 이동 · 선회를 풀면 중력을 받는다"
                : Ship.FollowBody != null ? "중력 비행 켬 — 조종을 시작하면 중력을 받는다" : "중력 비행 켬");
        }

        /// <summary>Space: 재현 멈춤 / 재생 (끝에서는 처음부터).</summary>
        public void CmdPlayPause()
        {
            if (Replay == null)
                return;
            if (Replay.AtEnd)
            {
                Replay.Seek(Replay.Probe.Path.Start);
                Clock.Paused = false;
                return;
            }
            Clock.Paused = !Clock.Paused;
        }

        /// <summary>B: 추진 방식 바꾸기 (성간 추진 ↔ 현재 기술).</summary>
        public void CmdPropulsion()
        {
            var next = Ship.Propulsion == Propulsion.Interstellar ? Propulsion.PresentDay : Propulsion.Interstellar;
            var faster = next == Propulsion.PresentDay && Ship.Speed > FlightTuning.PresentDayMaxSpeed;
            Ship.SetPropulsion(next);
            Notices.Show(next == Propulsion.PresentDay
                ? "현재 기술 — 최고 192 km/s (파커 태양 탐사선 기록), 3g, 부스트 없음" + (faster ? " · 192 km/s까지 감속" : "")
                : "성간 추진 — 광속의 99%까지, Shift 부스트");
        }

        /// <summary>시점 패널 버튼: 그 시점으로 바로.</summary>
        public void CmdSetView(ViewMode mode)
        {
            if (mode == ViewMode.Selected && Selection.Body == null)
            {
                Notices.Show("선택 시점은 천체를 고른 뒤에");
                return;
            }
            if (mode == Rig.Mode)
                return;
            Rig.SetMode(mode, FocusRotation, FocusPosition, Selection.Body);
            Notices.Show(mode == ViewMode.Selected ? $"선택 시점 — {Selection.Body.Name} 둘레" : Rig.ModeName);
        }

        // ── 프레임 ─────────────────────────────────────────

        private void Update()
        {
            if (!Ready)
                return;
            var realDt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            _fpsAccum += Time.unscaledDeltaTime;
            _fpsFrames++;
            if (_fpsAccum > 0.5f)
            {
                Fps = _fpsFrames / _fpsAccum;
                _fpsAccum = 0;
                _fpsFrames = 0;
            }

            var input = InputDisabled ? default : ReadInput();
            Core.Background.Pump(8); // 스레드가 없을 때만 할 일이 있다
            Weapons.FollowScene();
            var gameDt = Clock.Advance(realDt);
            System.Update(Clock.Seconds);
            StepFocus(input, realDt, gameDt);
            Plan.Update();
            Plan.UpdatePrediction();
            Rig.Update(FocusPosition, FocusRotation, Selection.Body, realDt);
            Render(realDt);
        }

        /// <summary>테스트용: 프레임을 기다리지 않고 한 단계 진행 + 그리기 준비.</summary>
        public void StepForCapture(ShipInput input, float realDt)
        {
            Weapons.FollowScene();
            var gameDt = Clock.Advance(realDt);
            System.Update(Clock.Seconds);
            StepFocus(input, realDt, gameDt);
            Rig.Update(FocusPosition, FocusRotation, Selection.Body, 10f);
            Render(realDt);
        }

        /// <summary>내 우주선을 한 단계 움직인다. 재현 중에는 탐사선만 움직이고 우주선은 그대로 둔다.</summary>
        private void StepFocus(ShipInput input, float realDt, double gameDt)
        {
            if (Replay == null)
            {
                Ship.Step(input, realDt, gameDt, System);
                return;
            }
            Replay.Update();
            if (Replay.AtEnd && !Clock.Paused)
            {
                Clock.Paused = true;
                Notices.Show($"{Replay.Probe.name} — 기록의 끝");
            }
        }

        /// <summary>엔진 불꽃 세기: 멈춰 있으면 0 (꺼짐), 움직이면 켜진다.</summary>
        private float EngineLevel()
        {
            if (Ship.Burning)
                return 1f;
            if (Ship.Orbiting)
                return 0.25f;
            if (Ship.Autopilot == AutopilotMode.Route)
                return 0f; // 분사할 때 말고는 엔진을 끄고 난다
            if (Ship.FastStopping && Ship.Speed > 0)
                return 0.7f;
            if (Ship.Autopilot != AutopilotMode.None)
                return Mathf.Max(Mathf.Abs(Ship.Throttle), 0.15f); // 자동 이동이 쓰는 추력 그대로
            var moving = Ship.Speed > 0.5 && !Ship.InGravity;
            return Mathf.Max(Mathf.Abs(Ship.Throttle), moving ? 0.35f : 0f);
        }

        /// <summary>감속하는 중: 주 엔진 대신 앞쪽 분사구가 뿜는다.</summary>
        private bool Braking => !Ship.Boosting && !Ship.Orbiting && !Ship.Burning && Ship.Autopilot != AutopilotMode.Route
            && (Ship.FastStopping && Ship.RelativeVelocity.Magnitude > 1 || Ship.Throttle < -0.01f);

        /// <summary>우주선에서 가장 크게 보이는 천체 (선체에 비치는 빛 · 풍경).</summary>
        private BodyView NearestView()
        {
            BodyView best = null;
            var bestSize = 0.0;
            foreach (var v in Views)
            {
                if (v.Body.Kind == BodyKind.Star)
                    continue;
                var size = v.Body.Radius / global::System.Math.Max((v.Body.Position - Ship.Position).Magnitude, 1);
                if (size <= bestSize)
                    continue;
                bestSize = size;
                best = v;
            }
            return best;
        }

        private ShipInput ReadInput()
        {
            if (Platform.Mobile)
                return ReadTouch();
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            var input = new ShipInput();
            if (kb == null)
                return input;

            if (Platform.Hide(kb).wasPressedThisFrame)
                UiHidden = !UiHidden;
            if (UiHidden && (Platform.Menu(kb).wasPressedThisFrame || Platform.Help(kb).wasPressedThisFrame))
                UiHidden = false; // 숨긴 채로 메뉴 · 조작법이 열리면 안 보이므로 먼저 UI를 되살린다
            else if (Platform.Menu(kb).wasPressedThisFrame)
            {
                if (HelpOpen) HelpOpen = false;
                else if (MenuOpen && SettingsOpen) SettingsOpen = false; // 설정 → 메뉴로
                else MenuOpen = !MenuOpen;
            }
            else if (Platform.Help(kb).wasPressedThisFrame)
                HelpOpen = !HelpOpen;
            if (MenuOpen)
                return input;
            if (kb.mKey.wasPressedThisFrame)
                CmdList();
            if (kb.pKey.wasPressedThisFrame) CmdProbes();

            if (kb.vKey.wasPressedThisFrame) CmdChaseView();
            if (kb.tKey.wasPressedThisFrame) CmdToggleOverlay();
            if (kb.nKey.wasPressedThisFrame) CmdToggleLabels();
            if (kb.yKey.wasPressedThisFrame) CmdCockpit();
            if (kb.periodKey.wasPressedThisFrame) Clock.WarpUp();
            if (kb.commaKey.wasPressedThisFrame) Clock.WarpDown();
            if (kb.slashKey.wasPressedThisFrame) Clock.WarpReset();
            if (Replay != null)
            {
                // 재현 중: 우주선 조종 대신 재생 조작
                if (kb.spaceKey.wasPressedThisFrame) CmdPlayPause();
                if (kb.leftBracketKey.wasPressedThisFrame) Replay.Step(-1);
                if (kb.rightBracketKey.wasPressedThisFrame) Replay.Step(1);
                if (mouse != null)
                    ReadMouse(mouse);
                return input;
            }
            if (kb.bKey.wasPressedThisFrame) CmdPropulsion();
            if (Ship.Propulsion == Propulsion.PresentDay && (kb.leftShiftKey.wasPressedThisFrame || kb.rightShiftKey.wasPressedThisFrame))
                Notices.Show("현재 기술에는 부스트가 없습니다 — B로 성간 추진");
            if (kb.oKey.wasPressedThisFrame) CmdPlan();
            if (kb.cKey.wasPressedThisFrame) CmdAttack();
            var button = FireButton && !_fireButtonWas;
            _fireButtonWas = FireButton;
            Weapons.Trigger(kb.zKey.wasPressedThisFrame || button, kb.zKey.isPressed || FireButton);
            if (kb.jKey.wasPressedThisFrame) CmdGravity();
            if (kb.fKey.wasPressedThisFrame) CmdApproach();
            if (kb.gKey.wasPressedThisFrame) CmdOrbit();

            input.Pitch = (kb.sKey.isPressed ? 1 : 0) - (kb.wKey.isPressed ? 1 : 0);
            input.Yaw = (kb.dKey.isPressed ? 1 : 0) - (kb.aKey.isPressed ? 1 : 0);
            input.ThrottleUp = kb.qKey.isPressed;
            input.ThrottleDown = kb.eKey.isPressed;
            input.Stop = kb.xKey.wasPressedThisFrame;
            input.Boost = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;

            if (mouse != null)
                ReadMouse(mouse);
            return input;
        }

        // ── 손가락 (폰판) ────────────────────────────────────
        // 화면 단추 · 조종 원은 MobileUi가 읽고, 여기서는 우주 쪽을 만진 손가락만 본다: 하나 = 시점 회전 · 누르면 고르기, 둘 = 거리.

        /// <summary>화면 단추와 조종 원의 지금 상태.</summary>
        public ShipInput TouchControls;

        private readonly Dictionary<int, Vector2> _fingers = new();
        private bool _touchMoved, _touched;
        private float _pinch;

        private ShipInput ReadTouch()
        {
            var input = MenuOpen ? default : TouchControls;
            TouchControls.Stop = false;
            var screen = Touchscreen.current;
            if (screen != null)
                ReadFingers(screen);
            if (!_touched && Mouse.current != null && !MenuOpen)
                ReadMouse(Mouse.current); // 마우스를 쓰는 기기
            if (input.Boost && Ship.Propulsion == Propulsion.PresentDay)
                input.Boost = false;
            // 공격: 창의 발사 단추를 누르는 동안 (키보드의 Z와 같다)
            var fire = FireButton && Replay == null && !MenuOpen;
            Weapons.Trigger(fire && !_fireButtonWas, fire);
            _fireButtonWas = fire;
            if (Replay != null)
                return default; // 재현 중에는 우주선을 조종하지 않는다
            return input;
        }

        private void ReadFingers(Touchscreen screen)
        {
            var sum = Vector2.zero;
            foreach (var touch in screen.touches)
            {
                var id = touch.touchId.ReadValue();
                var phase = touch.phase.ReadValue();
                var pos = touch.position.ReadValue();
                if (phase == UnityEngine.InputSystem.TouchPhase.Began && !_fingers.ContainsKey(id))
                {
                    _touched = true;
                    if (MenuOpen || HelpOpen || UiRoot.Instance != null && UiRoot.Instance.BlocksPointer(pos))
                        continue;
                    if (_fingers.Count == 0)
                    {
                        _touchMoved = false;
                        _pressPos = pos;
                    }
                    _fingers[id] = pos;
                    _pinch = 0;
                    continue;
                }
                if (!_fingers.TryGetValue(id, out var last))
                    continue;
                if (phase is UnityEngine.InputSystem.TouchPhase.Ended or UnityEngine.InputSystem.TouchPhase.Canceled or UnityEngine.InputSystem.TouchPhase.None)
                {
                    _fingers.Remove(id);
                    _pinch = 0;
                    if (phase == UnityEngine.InputSystem.TouchPhase.Ended && _fingers.Count == 0 && !_touchMoved)
                        PickAt(pos);
                    continue;
                }
                sum += pos - last;
                _fingers[id] = pos;
                if (Vector2.Distance(pos, _pressPos) > 10f * Platform.Ratio || _fingers.Count > 1)
                    _touchMoved = true;
            }
            if (_fingers.Count == 1 && _touchMoved)
                Rig.Rotate(sum / Platform.Ratio * 0.9f);
            else if (_fingers.Count == 2)
            {
                Vector2 a = default, b = default;
                var i = 0;
                foreach (var p in _fingers.Values)
                    if (i++ == 0) a = p; else b = p;
                var d = Mathf.Max(Vector2.Distance(a, b), 1);
                if (_pinch > 0)
                    Rig.Scroll(Mathf.Clamp(Mathf.Log(d / _pinch) * 14f, -3f, 3f)); // 두 배로 벌리면 휠 열 칸쯤
                _pinch = d;
            }
        }

        private void ReadMouse(Mouse mouse)
        {
            var pos = mouse.position.ReadValue();
            var overUi = UiRoot.Instance != null && UiRoot.Instance.BlocksPointer(pos);
            var scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f && !overUi)
                Rig.Scroll(Mathf.Clamp(scroll, -2f, 2f)); // 굴린 양만큼 (휠 한 칸 ≈ 1, 트랙패드는 조금씩)

            if (mouse.leftButton.wasPressedThisFrame && !overUi)
            {
                _leftPressed = true;
                _pressPos = pos;
            }
            if (_leftPressed && !_dragging && Vector2.Distance(pos, _pressPos) > 12f)
                _dragging = true;
            if (mouse.leftButton.wasReleasedThisFrame)
            {
                if (_leftPressed && !_dragging)
                    PickAt(pos);
                _leftPressed = false;
            }
            if ((_dragging && mouse.leftButton.isPressed) || mouse.rightButton.isPressed)
                Rig.Rotate(mouse.delta.ReadValue());
            if (!mouse.leftButton.isPressed)
                _dragging = false;
        }

        /// <summary>클릭으로 고르기: 천체 원 + 여유 28픽셀, 겹치면 화면에서 작은 것.</summary>
        private void AddView(Body b)
        {
            if (_viewOf.ContainsKey(b))
                return;
            var v = new BodyView(b, _world);
            Views.Add(v);
            _viewOf[b] = v;
            if (b.IsMinor)
                Asteroids?.Hide(b); // 같은 천체가 점으로 한 번 더 찍히지 않게
        }

        /// <summary>이름 있는 소천체 하나를 천체로 만들어 고른다 (목록 · 검색에서도 쓴다).</summary>
        public Body SelectCatalog(int i)
        {
            var b = System.Materialize(Catalog, i);
            AddView(b);
            Selection.Select(b);
            return b;
        }

        /// <summary>혜성 하나를 천체로 만들어 고른다 (목록에서).</summary>
        public Body SelectComet(int i)
        {
            var b = System.MaterializeComet(Comets, i);
            AddView(b);
            Selection.Select(b);
            return b;
        }

        /// <summary>화면 위치 근처의 이름 있는 소천체 (없으면 -1). 이름 없는 점은 고르지 않는다.</summary>
        private int PickCatalog(Vector2 screen, float radiusPx)
        {
            if (Catalog == null || Catalog.Count == 0)
                return -1;
            var camPos = Rig.Position;
            var sun = System.Sun.Position;
            var t = Clock.Seconds;
            var best = -1;
            var bestD = radiusPx;
            for (var i = 0; i < Catalog.Count; i++)
            {
                var rel = (sun + Catalog.HeliocentricPosition(i, t) - camPos).ToVector3();
                var sp = Cam.WorldToScreenPoint(rel);
                if (sp.z <= 0)
                    continue;
                var d = Vector2.Distance(new Vector2(sp.x, sp.y), screen);
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return best;
        }

        private void PickAt(Vector2 screen)
        {
            if (AttackOpen && Replay == null && Weapons.TryAim(Cam.ScreenPointToRay(screen)))
                return;
            BodyView best = null;
            foreach (var v in Views)
            {
                if (!v.Shown)
                    continue;
                var sp = Cam.WorldToScreenPoint(v.CameraRelative);
                if (sp.z <= 0)
                    continue;
                var r = Mathf.Max(v.PixelRadius, 0) + 28f;
                if (Vector2.Distance(new Vector2(sp.x, sp.y), screen) <= r && (best == null || v.PixelRadius < best.PixelRadius))
                    best = v;
            }
            if (best != null)
            {
                Selection.Select(best.Body);
                return;
            }
            var c = PickCatalog(screen, 14f);
            if (c >= 0)
                SelectCatalog(c);
            else
                Selection.Clear();
        }

        // ── 그리기 ─────────────────────────────────────────

        private void Render(float realDt)
        {
            var camPos = Rig.Position;
            Cam.transform.SetPositionAndRotation(Vector3.zero, Rig.Rotation);
            var pixelsPerRadian = ViewHeight / (Cam.fieldOfView * Mathf.Deg2Rad);
            var t = Clock.Seconds;

            var nearest = double.MaxValue;
            foreach (var v in Views)
            {
                v.Sync(camPos, pixelsPerRadian, t);
                nearest = global::System.Math.Min(nearest, v.Distance - v.Body.EquatorialRadius);
            }
            // 조종석에서는 우주선을 그리지 않으니 가까운 앞면을 우주선에 맞출 필요가 없다 (깊이 정밀도를 아낀다).
            CameraRig.SetClipPlanes(Cam, Rig.Cockpit ? double.MaxValue : Rig.DistanceToShip, nearest);

            var sunRel = (System.Sun.Position - camPos).ToVector3();
            Shader.SetGlobalVector("_SV_SunPos", sunRel);
            Shader.SetGlobalFloat("_SV_SunRadius", (float)System.Sun.Radius);
            Impacts.Sync(camPos, pixelsPerRadian, realDt);
            Shader.SetGlobalVector("_SV_SunColor", (Vector4)(new Color(1f, 0.97f, 0.93f, 1f) * Impacts.SunLight));

            _shipView.Root.SetPositionAndRotation((Ship.Position - camPos).ToVector3(), Ship.Rotation);
            // 조종석 시점: 우주선 전체(선체 · 불꽃 · 항해등 · 엔진 빛)를 숨긴다. 매 프레임 시점으로 정하므로 나오면 바로 다시 보인다.
            _shipView.Root.gameObject.SetActive(Replay == null && !Rig.Cockpit && Rig.DistanceToShip < 2e6);
            _shipView.SetLight(NearestView(), camPos);
            Weapons.Render(camPos, _shipView, Impacts, realDt);
            Sound.UpdateAttack(Weapons.Lasing, Impacts.Rumble, realDt);
            _shipView.SetThrust(EngineLevel(), Ship.Boosting, Braking, Ship.Turning, realDt);
            Sound.Update(Views, Rig.Rotation, Replay != null ? 1e12 : (Ship.Position - camPos).Magnitude, EngineLevel(), Ship.Boosting, realDt);
            var sunToShip = (FocusPosition - System.Sun.Position).Normalized.ToVector3();
            _sunLight.transform.rotation = Quaternion.LookRotation(sunToShip);
            var au = (float)((FocusPosition - System.Sun.Position).Magnitude / Units.AU);
            _sunLight.intensity = 1.6f * Mathf.Clamp(Mathf.Pow(Mathf.Max(au, 0.05f), -0.5f), 0.3f, 2f);
            _sunLight.color = new Color(1f, 0.97f, 0.93f) * Impacts.SunLight;

            _sky.Draw();
            if (Overlay)
                Asteroids.Draw(t, camPos); // 소천체 점도 표시용 (실제 크기면 km 크기라 안 보인다)

            _dots.Begin();
            foreach (var v in Views)
            {
                v.UpdateVisibility(Selection.Body, Ship, pixelsPerRadian);
                if ((Overlay || v.Body.Kind == BodyKind.Star) && v.DotRadius > 0)
                    _dots.Add(v.CameraRelative, v.DotRadius, v.DotColor);
            }
            Replay?.Render(camPos, pixelsPerRadian, Overlay, _dots);
            _orbits.Begin();
            if (Overlay)
            {
                foreach (var v in Views)
                {
                    var b = v.Body;
                    if (b.Destroyed || b.FreeAt(t) != null || b.Parent is { Destroyed: true })
                        continue; // 원래 궤도를 벗어났다
                    if (b == Selection.Body)
                        _orbits.AddOrbit(b, t, camPos, OrbitLines.SelectedColor);
                    else if (b.Kind == BodyKind.Planet)
                        _orbits.AddOrbit(b, t, camPos, OrbitLines.PlanetColor);
                    else if (b.Kind == BodyKind.Moon && v.ShowMoonOrbit)
                        _orbits.AddOrbit(b, t, camPos, OrbitLines.MoonColor);
                }
                Replay?.DrawPath(_orbits, camPos);
                if (Replay == null)
                    Plan.Draw(_orbits, _dots, camPos);
                // 선회 경로 (G로 가는 중에도 미리 보여 준다)
                if (Replay == null && Ship.OrbitPath(out var oc, out var e1, out var e2, out var orad, out var oang))
                    _orbits.AddCircle(oc, e1, e2, orad, oang, camPos, new Color(0.5f, 1f, 0.65f, 0.6f));
                // 진행 방향: 우주선 앞쪽으로 짧게, 끝으로 갈수록 흐려진다 (선회 중에는 경로가 대신한다).
                var vel = Ship.RelativeVelocity;
                if (Replay == null && vel.SqrMagnitude > 1 && !Ship.Orbiting && Ship.Autopilot != AutopilotMode.Route && !Rig.Cockpit)
                {
                    var dir = vel.Normalized.ToVector3();
                    var shipAt = (Ship.Position - camPos).ToVector3();
                    var cam = (float)Rig.DistanceToShip;
                    var from = shipAt + dir * Mathf.Max(FlightTuning.ShipLength * 0.6f, cam * 0.05f);
                    var to = shipAt + dir * Mathf.Max(FlightTuning.ShipLength * 3f, cam * 0.45f);
                    _orbits.AddSegment(from, to, new Color(0.5f, 1f, 0.65f, 0.55f), new Color(0.5f, 1f, 0.65f, 0f));
                }
            }
            if (Replay != null || !Overlay)
                Plan.Marks.Clear();
            _dots.Draw();
            _orbits.Draw();
        }
    }
}
