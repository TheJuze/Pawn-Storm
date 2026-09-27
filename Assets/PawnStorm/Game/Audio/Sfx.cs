using UnityEngine;

namespace PawnStorm.Game
{
    /// <summary>Procedurally generated sounds, so the project needs no audio files.</summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class Sfx : MonoBehaviour
    {
        AudioSource _source;
        AudioClip _move, _capture, _win, _lose, _lowTime, _end;

        public bool Enabled { get; set; } = true;

        void Awake()
        {
            _source = GetComponent<AudioSource>();
            _source.playOnAwake = false;
            _move = Tone("move", 520f, 0.05f, 0.5f);
            _capture = Tone("capture", 330f, 0.09f, 0.6f);
            _win = Chirp("win", 440f, 880f, 0.22f);
            _lose = Chirp("lose", 440f, 180f, 0.28f);
            _lowTime = Tone("lowtime", 1000f, 0.12f, 0.45f);
            _end = Chirp("end", 660f, 330f, 0.4f);
        }

        public void Move() => Play(_move);
        public void Capture() => Play(_capture);
        public void DuelWon() => Play(_win);
        public void DuelLost() => Play(_lose);
        public void LowTime() => Play(_lowTime);
        public void GameEnd() => Play(_end);

        void Play(AudioClip clip)
        {
            if (Enabled && clip != null) _source.PlayOneShot(clip);
        }

        const int Rate = 44100;

        static AudioClip Tone(string name, float freq, float seconds, float volume)
        {
            int n = (int)(Rate * seconds);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float env = 1f - i / (float)n;
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * i / Rate) * env * env * volume;
            }
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static AudioClip Chirp(string name, float from, float to, float seconds)
        {
            int n = (int)(Rate * seconds);
            var data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float k = i / (float)n;
                phase += 2f * Mathf.PI * Mathf.Lerp(from, to, k) / Rate;
                data[i] = Mathf.Sin(phase) * (1f - k) * 0.5f;
            }
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
