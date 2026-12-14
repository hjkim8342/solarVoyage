using System.Collections.Generic;
using SolarVoyage.Client.Render;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Data.Tuning;
using UnityEngine;

namespace SolarVoyage.Client.Audio
{
    /// <summary>
    /// 게임 소리: 배경음(두 곡을 번갈아) · 우주선(실내 소리, 엔진, 부스트) · 천체(가까운 두 개까지).
    /// 듣는 곳은 카메라다. 그래서 우주선으로 다가가도, 선택 시점으로 멀리 있는 천체를 가까이 봐도 그 천체의 소리가 난다.
    /// 소리 파일은 tools/make_sounds.py가 만든다.
    /// </summary>
    public sealed class GameAudio
    {
        private const float MusicFade = 8f;

        private readonly Transform _root;
        private readonly Dictionary<string, AudioClip> _clips = new();
        private readonly AudioSource _music, _hum, _engine, _boost, _laser, _rumble, _shot;
        private float _laserLevel, _rumbleLevel;
        private readonly AudioClip[] _tracks;
        private int _track;
        private float _engineLevel, _boostLevel, _shipNear;

        private sealed class Voice
        {
            public AudioSource Source;
            public Body Body;
            public float Level, Wanted, Pan;
        }

        private readonly Voice[] _voices = new Voice[2];

        public GameAudio(Camera cam)
        {
            if (Object.FindFirstObjectByType<AudioListener>() == null)
                cam.gameObject.AddComponent<AudioListener>();
            AudioListener.volume = 0.8f; // 여러 소리가 겹쳐도 깨지지 않게 여유
            _root = new GameObject("Audio").transform;
            _tracks = new[] { Clip("music_drift"), Clip("music_horizon") };
            _music = Source("Music", _tracks[0], false);
            _hum = Source("Ship Hum", Clip("ship_hum"), true);
            _engine = Source("Ship Engine", Clip("ship_engine"), true);
            _boost = Source("Ship Boost", Clip("ship_boost"), true);
            for (var i = 0; i < _voices.Length; i++)
                _voices[i] = new Voice { Source = Source("Body " + i, null, true) };
            _laser = Source("Laser", Clip("attack_laser"), true);
            _rumble = Source("Rumble", Clip("attack_rumble"), true);
            _shot = Source("Shot", null, false);
            _shot.volume = 1;
            _laser.Play();
            _rumble.Play();
            _music.Play();
            _hum.Play();
            _engine.Play();
            _boost.Play();
        }

        /// <summary>지금 소리가 나는 천체와 크기 (테스트용).</summary>
        public float LevelOf(Body b)
        {
            foreach (var v in _voices)
                if (v.Body == b)
                    return v.Level;
            return 0;
        }

        public float ShipLevel => _shipNear;

        private AudioClip Clip(string name)
        {
            if (!_clips.TryGetValue(name, out var c))
            {
                c = Resources.Load<AudioClip>("Audio/" + name);
                if (c == null)
                    Debug.LogError($"소리 파일이 없습니다: {name}");
                _clips[name] = c;
            }
            return c;
        }

        private AudioSource Source(string name, AudioClip clip, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = clip;
            s.loop = loop;
            s.playOnAwake = false;
            s.spatialBlend = 0; // 거리 · 방향은 직접 정한다 (거리가 float 3D 소리로 다루기에는 너무 크다)
            s.volume = 0;
            return s;
        }

        /// <param name="engine">엔진 세기 0~1 (불꽃과 같은 값)</param>
        /// <param name="cameraToShip">카메라 ~ 우주선 (m)</param>
        public void Update(List<BodyView> views, Quaternion camRotation, double cameraToShip, float engine, bool boosting, float dt)
        {
            UpdateMusic();
            UpdateShip(cameraToShip, engine, boosting, dt);
            UpdateBodies(views, camRotation, dt);
        }

        /// <summary>레이저를 쏘는 소리와, 충돌 뒤에 이어지는 무너지는 소리 (rumble 0 ~ 1).</summary>
        public void UpdateAttack(bool lasing, float rumble, float dt)
        {
            var gain = SoundSettings.Gain(SoundGroup.Ship);
            _laserLevel = Mathf.MoveTowards(_laserLevel, lasing ? 1 : 0, dt * 6);
            _rumbleLevel = Mathf.MoveTowards(_rumbleLevel, rumble, dt * (rumble > _rumbleLevel ? 2.5f : 0.4f));
            _laser.volume = gain * _laserLevel * 0.7f;
            _rumble.volume = gain * _rumbleLevel;
        }

        /// <summary>한 번 나는 소리: 발사 · 등급별 충돌.</summary>
        public void Play(string clip, float volume)
        {
            var c = Clip(clip);
            if (c != null)
                _shot.PlayOneShot(c, volume * SoundSettings.Gain(SoundGroup.Ship));
        }

        /// <summary>울리고 있는 공격 소리를 모두 끊는다 (전체 복구).</summary>
        public void StopAttack()
        {
            _shot.Stop();
            _laserLevel = _rumbleLevel = 0;
        }

        private void UpdateMusic()
        {
            var clip = _music.clip;
            if (clip == null)
                return;
            if (!_music.isPlaying && Application.isFocused)
            {
                _track = (_track + 1) % _tracks.Length;
                _music.clip = clip = _tracks[_track];
                _music.Play();
            }
            var fade = Mathf.Clamp01(Mathf.Min(_music.time, clip.length - _music.time) / MusicFade);
            _music.volume = SoundSettings.Gain(SoundGroup.Music) * Mathf.SmoothStep(0, 1, fade);
        }

        private void UpdateShip(double cameraToShip, float engine, bool boosting, float dt)
        {
            // 우주선에서 멀어지면 (줌을 빼거나 다른 천체를 보면) 작아진다: 500 m까지 그대로, 50 km면 안 들린다.
            var far = cameraToShip <= 500 ? 0 : System.Math.Log10(cameraToShip / 500) / 2;
            _shipNear = Mathf.MoveTowards(_shipNear, 1f - Mathf.Clamp01((float)far), dt * 1.5f);
            _engineLevel = Mathf.MoveTowards(_engineLevel, Mathf.Clamp01(engine), dt * 1.2f);
            _boostLevel = Mathf.MoveTowards(_boostLevel, boosting ? 1f : 0f, dt * (boosting ? 1.4f : 0.8f));
            var gain = SoundSettings.Gain(SoundGroup.Ship) * _shipNear * _shipNear;
            _hum.volume = gain * 0.35f;
            _engine.volume = gain * Mathf.Pow(_engineLevel, 1.3f) * 0.9f;
            _engine.pitch = 0.82f + 0.3f * _engineLevel + 0.12f * _boostLevel;
            _boost.volume = gain * _boostLevel;
            _boost.pitch = 0.75f + 0.3f * _boostLevel;
        }

        private void UpdateBodies(List<BodyView> views, Quaternion camRotation, float dt)
        {
            // 가장 크게 들릴 천체 둘
            BodyView a = null, b = null;
            double na = 0, nb = 0;
            foreach (var v in views)
            {
                var n = SoundTuning.Nearness(v.Body, v.Distance);
                if (n <= 0)
                    continue;
                if (n > na || (n == na && a != null && v.Body.Radius > a.Body.Radius))
                {
                    (b, nb) = (a, na);
                    (a, na) = (v, n);
                }
                else if (n > nb)
                    (b, nb) = (v, n);
            }
            foreach (var voice in _voices)
                voice.Wanted = 0;
            Assign(a, (float)na, 1f, camRotation);
            Assign(b, (float)nb, 0.6f, camRotation);

            var gain = SoundSettings.Gain(SoundGroup.Bodies);
            foreach (var v in _voices)
            {
                v.Level = Mathf.MoveTowards(v.Level, v.Wanted, dt * 0.7f);
                v.Source.volume = gain * v.Level * v.Level;
                v.Source.panStereo = Mathf.MoveTowards(v.Source.panStereo, v.Pan, dt * 1.5f);
                if (v.Level <= 0 && v.Wanted <= 0 && v.Body != null)
                {
                    v.Source.Stop();
                    v.Body = null;
                }
            }
        }

        private void Assign(BodyView view, float level, float weight, Quaternion camRotation)
        {
            if (view == null)
                return;
            Voice slot = null;
            foreach (var v in _voices)
                if (v.Body == view.Body)
                    slot = v;
            if (slot == null)
                foreach (var v in _voices)
                    if (v.Body == null)
                    {
                        slot = v;
                        break;
                    }
            if (slot == null)
                return; // 둘 다 쓰는 중: 물러나는 소리가 잦아들면 들어간다
            if (slot.Body == null)
            {
                slot.Body = view.Body;
                slot.Level = 0;
                slot.Source.clip = Clip(SoundTuning.ClipFor(view.Body));
                slot.Source.pitch = PitchOf(view.Body);
                slot.Source.Play();
                if (slot.Source.clip != null)
                    slot.Source.timeSamples = (int)(Random.value * (slot.Source.clip.samples - 1));
            }
            slot.Wanted = level * weight;
            // 방향: 화면 오른쪽이면 오른쪽에서. 바로 곁이면 온 사방에서 나는 것처럼 가운데로.
            var dir = view.CameraRelative.normalized;
            var size = Mathf.Clamp01((float)(view.Body.Radius / System.Math.Max(view.Distance, 1)) * 2f);
            slot.Pan = Vector3.Dot(camRotation * Vector3.right, dir) * 0.7f * (1f - size);
        }

        /// <summary>같은 소리를 쓰는 작은 천체끼리 다르게: 클수록 낮게.</summary>
        private static float PitchOf(Body b)
        {
            if (b.Kind is BodyKind.Star or BodyKind.Planet)
                return 1f;
            var km = System.Math.Max(b.Radius / 1000, 0.1);
            return Mathf.Clamp(1.25f - 0.12f * (float)System.Math.Log10(km), 0.8f, 1.35f);
        }
    }
}
