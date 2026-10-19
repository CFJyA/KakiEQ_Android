using System;

namespace KakiEQ_Android.Services.Audio
{
    public class MobileEqualizer : EqualizerBase
    {
        private static readonly float[] DefaultBands = new float[]
        {
            32f, 64f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f
        };

        private readonly float[] _gains = new float[10];
        private bool _isEnabled = true;

        public override float[] Bands => DefaultBands;
        public override float MinGain => -15f;
        public override float MaxGain => 15f;

        public override bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                _isEnabled = value;
                ApplyToPlatformEqualizer();
            }
        }

        public Action? OnGainsChanged { get; set; }

#if ANDROID
        private Android.Media.Audiofx.Equalizer? _androidEq;

        public void AttachAndroidAudioSession(int audioSessionId)
        {
            try
            {
                _androidEq?.Release();
                _androidEq = new Android.Media.Audiofx.Equalizer(0, audioSessionId);
                _androidEq.SetEnabled(_isEnabled);
                ApplyToPlatformEqualizer();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MobileEqualizer] Android EQ attach warning: {ex.Message}");
            }
        }
#endif

        public override void SetBandGain(int bandIndex, float gain)
        {
            if (bandIndex < 0 || bandIndex >= _gains.Length) return;
            _gains[bandIndex] = Math.Clamp(gain, MinGain, MaxGain);
            ApplyToPlatformEqualizer();
            OnGainsChanged?.Invoke();
        }

        public override float GetBandGain(int bandIndex)
        {
            if (bandIndex < 0 || bandIndex >= _gains.Length) return 0f;
            return _gains[bandIndex];
        }

        public override void Reset()
        {
            for (int i = 0; i < _gains.Length; i++)
            {
                _gains[i] = 0f;
            }
            ApplyToPlatformEqualizer();
            OnGainsChanged?.Invoke();
        }

        public void ApplyToPlatformEqualizer()
        {
#if ANDROID
            try
            {
                if (_androidEq != null)
                {
                    _androidEq.SetEnabled(_isEnabled);
                    if (_isEnabled)
                    {
                        short numBands = _androidEq.NumberOfBands;
                        for (short i = 0; i < numBands; i++)
                        {
                            int mappedIndex = (int)Math.Round((double)i / (numBands - 1) * (_gains.Length - 1));
                            mappedIndex = Math.Clamp(mappedIndex, 0, _gains.Length - 1);
                            short millibels = (short)(_gains[mappedIndex] * 100);
                            _androidEq.SetBandLevel(i, millibels);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MobileEqualizer] Android EQ apply error: {ex.Message}");
            }
#endif
        }
    }
}
