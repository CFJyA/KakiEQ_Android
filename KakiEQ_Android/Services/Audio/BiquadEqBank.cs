using System;

namespace KakiEQ_Android.Services.Audio
{
    /// <summary>
    /// Bancos de filtros biquad IIR de precisión 32-bit float (RBJ Audio EQ Cookbook)
    /// más limitador suave anti-clipping, filtro Mid/Side Karaoke DSP en tiempo real
    /// y descomposición Stem-Morphing de 3 bandas (210 Hz / 4.2 kHz).
    /// </summary>
    public sealed class BiquadEqBank
    {
        public static readonly float[] DefaultFrequencies =
        {
            32f, 64f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f
        };

        private const int BandCount = 10;
        private const int MaxChannels = 8;

        private readonly object _coeffLock = new();
        private int _sampleRate = 48000;
        private int _channels = 2;
        private bool _isEnabled = true;
        private float _preampDb = 0f;
        private float _preampLinear = 1f;
        private readonly float[] _gains = new float[BandCount];

        // Coefficients per band: b0, b1, b2, a1, a2
        private readonly float[] _b0 = new float[BandCount];
        private readonly float[] _b1 = new float[BandCount];
        private readonly float[] _b2 = new float[BandCount];
        private readonly float[] _a1 = new float[BandCount];
        private readonly float[] _a2 = new float[BandCount];

        // Filter state [band * MaxChannels + channel]
        private readonly float[] _z1 = new float[BandCount * MaxChannels];
        private readonly float[] _z2 = new float[BandCount * MaxChannels];

        public BiquadEqBank()
        {
            for (int i = 0; i < BandCount; i++)
            {
                _b0[i] = 1f;
            }
        }

        public void Configure(int sampleRate, int channels)
        {
            lock (_coeffLock)
            {
                _sampleRate = Math.Clamp(sampleRate, 8000, 384000);
                _channels = Math.Clamp(channels, 1, MaxChannels);
                Array.Clear(_z1, 0, _z1.Length);
                Array.Clear(_z2, 0, _z2.Length);
                RecomputeAllLocked();
            }
        }

        public void ResetStates()
        {
            lock (_coeffLock)
            {
                Array.Clear(_z1, 0, _z1.Length);
                Array.Clear(_z2, 0, _z2.Length);
            }
        }

        public void UpdateParameters(bool isEnabled, float preampDb, ReadOnlySpan<float> bandGains)
        {
            lock (_coeffLock)
            {
                _isEnabled = isEnabled;
                _preampDb = Math.Clamp(preampDb, -15f, 15f);
                _preampLinear = _isEnabled ? MathF.Pow(10f, _preampDb / 20f) : 1f;

                int copyLen = Math.Min(BandCount, bandGains.Length);
                for (int i = 0; i < copyLen; i++)
                {
                    _gains[i] = Math.Clamp(bandGains[i], -15f, 15f);
                }
                RecomputeAllLocked();
            }
        }

        public void SetBandGain(int index, float gainDb)
        {
            if (index < 0 || index >= BandCount) return;
            lock (_coeffLock)
            {
                _gains[index] = Math.Clamp(gainDb, -15f, 15f);
                RecomputeBandLocked(index);
            }
        }

        private void RecomputeAllLocked()
        {
            for (int b = 0; b < BandCount; b++)
            {
                RecomputeBandLocked(b);
            }
        }

        private void RecomputeBandLocked(int b)
        {
            float db = _isEnabled ? _gains[b] : 0f;
            if (MathF.Abs(db) < 0.05f)
            {
                _b0[b] = 1f;
                _b1[b] = 0f;
                _b2[b] = 0f;
                _a1[b] = 0f;
                _a2[b] = 0f;
                return;
            }

            float freq = MathF.Min(DefaultFrequencies[b], _sampleRate * 0.44f);
            float omega = 2f * MathF.PI * freq / _sampleRate;
            float sinW = MathF.Sin(omega);
            float cosW = MathF.Cos(omega);
            float a = MathF.Pow(10f, db / 40f);
            const float q = 1.41f; // ~1 octave smooth musical Q matching DXParamEQ 18 semitones
            float alpha = sinW / (2f * q);

            float b0 = 1f + alpha * a;
            float b1 = -2f * cosW;
            float b2 = 1f - alpha * a;
            float a0 = 1f + alpha / a;
            float a1 = -2f * cosW;
            float a2 = 1f - alpha / a;

            float invA0 = 1f / a0;
            _b0[b] = b0 * invA0;
            _b1[b] = b1 * invA0;
            _b2[b] = b2 * invA0;
            _a1[b] = a1 * invA0;
            _a2[b] = a2 * invA0;
        }

        public void ProcessInterleavedInPlace(float[] buffer, int frames, int channels)
        {
            if (frames <= 0 || buffer.Length == 0) return;

            lock (_coeffLock)
            {
                if (!_isEnabled) return;

                int ch = Math.Clamp(channels, 1, MaxChannels);
                float preamp = _preampLinear;
                bool hasPreamp = MathF.Abs(preamp - 1f) > 0.001f;

                int activeBandsMask = 0;
                for (int b = 0; b < BandCount; b++)
                {
                    if (MathF.Abs(_gains[b]) >= 0.05f && DefaultFrequencies[b] < _sampleRate * 0.49f)
                    {
                        activeBandsMask |= 1 << b;
                    }
                }

                if (!hasPreamp && activeBandsMask == 0) return;

                int totalSamples = frames * ch;
                if (hasPreamp)
                {
                    for (int i = 0; i < totalSamples; i++)
                    {
                        buffer[i] *= preamp;
                    }
                }

                for (int b = 0; b < BandCount; b++)
                {
                    if ((activeBandsMask & (1 << b)) == 0) continue;

                    float b0 = _b0[b];
                    float b1 = _b1[b];
                    float b2 = _b2[b];
                    float a1 = _a1[b];
                    float a2 = _a2[b];
                    int stateBase = b * MaxChannels;

                    for (int c = 0; c < ch; c++)
                    {
                        float z1 = _z1[stateBase + c];
                        float z2 = _z2[stateBase + c];

                        for (int idx = c; idx < totalSamples; idx += ch)
                        {
                            float x = buffer[idx];
                            float y = b0 * x + z1;
                            z1 = b1 * x - a1 * y + z2;
                            z2 = b2 * x - a2 * y;

                            // Anti-denormal guard
                            if (MathF.Abs(z1) < 1e-18f) z1 = 0f;
                            if (MathF.Abs(z2) < 1e-18f) z2 = 0f;
                            buffer[idx] = y;
                        }

                        _z1[stateBase + c] = z1;
                        _z2[stateBase + c] = z2;
                    }
                }
            }
        }

        public static float SoftLimit(float x)
        {
            float abs = MathF.Abs(x);
            if (abs <= 0.89f) return x;
            // Smooth cubic/tanh knee from 0.89 to 0.99
            float sign = MathF.Sign(x);
            float excess = (abs - 0.89f) / 0.11f;
            float knee = 0.89f + 0.105f * MathF.Tanh(excess);
            return sign * MathF.Min(0.995f, knee);
        }
    }

    /// <summary>
    /// Estado de filtros crossover para Stem-Morphing (210 Hz graves / 4.2 kHz agudos) y Karaoke DSP Mid/Side.
    /// </summary>
    public sealed class StemAndVocalDspState
    {
        public float LpL;
        public float LpR;
        public float HpStateL;
        public float HpStateR;
        public float AlphaLow = 0.029f;
        public float AlphaHigh = 0.43f;
        public int Channels = 2;

        // Karaoke vocal band state (150 Hz .. 4.8 kHz)
        private float _vLpL;
        private float _vLpR;
        private float _vHpL;
        private float _vHpR;
        private float _alphaVocalLow = 0.02f;
        private float _alphaVocalHigh = 0.47f;

        public void Configure(int sampleRate, int channels = 2)
        {
            int sr = Math.Max(8000, sampleRate);
            Channels = Math.Max(1, channels);
            AlphaLow = 1f - MathF.Exp(-2f * MathF.PI * 210f / sr);
            AlphaHigh = 1f - MathF.Exp(-2f * MathF.PI * 4200f / sr);
            _alphaVocalLow = 1f - MathF.Exp(-2f * MathF.PI * 155f / sr);
            _alphaVocalHigh = 1f - MathF.Exp(-2f * MathF.PI * 4800f / sr);
            Reset();
        }

        public void Reset()
        {
            LpL = LpR = HpStateL = HpStateR = 0f;
            _vLpL = _vLpR = _vHpL = _vHpR = 0f;
        }

        public void ApplyStemMorph(float[] data, int totalSamples, float bassGain, float vocalGain, float sideGain, float highGain)
        {
            int ch = Math.Max(1, Channels);
            float aLow = AlphaLow;
            float aHigh = AlphaHigh;

            if (ch == 1)
            {
                for (int i = 0; i < totalSamples; i++)
                {
                    float s = data[i];
                    LpL += aLow * (s - LpL);
                    HpStateL += aHigh * (s - HpStateL);
                    float low = LpL;
                    float band = HpStateL - low;
                    float high = s - HpStateL;
                    data[i] = Math.Clamp(low * bassGain + band * vocalGain + high * highGain, -0.98f, 0.98f);
                }
                return;
            }

            for (int i = 0; i + 1 < totalSamples; i += ch)
            {
                float l = data[i];
                float r = data[i + 1];

                LpL += aLow * (l - LpL);
                LpR += aLow * (r - LpR);
                HpStateL += aHigh * (l - HpStateL);
                HpStateR += aHigh * (r - HpStateR);

                float lowL = LpL;
                float lowR = LpR;
                float bandL = HpStateL - lowL;
                float bandR = HpStateR - lowR;
                float highL = l - HpStateL;
                float highR = r - HpStateR;

                float midVocal = 0.5f * (bandL + bandR);
                float sideInst = 0.5f * (bandL - bandR);

                float morphMid = midVocal * vocalGain;
                float morphSide = sideInst * sideGain;

                data[i] = Math.Clamp(lowL * bassGain + morphMid + morphSide + highL * highGain, -0.98f, 0.98f);
                data[i + 1] = Math.Clamp(lowR * bassGain + morphMid - morphSide + highR * highGain, -0.98f, 0.98f);
            }
        }

        /// <summary>
        /// Atenuación vocal Mid/Side en tiempo real preservando graves (&lt;155 Hz) y ambiente estéreo lateral.
        /// </summary>
        public void ApplyInstantVocalSuppression(float[] data, int totalSamples, float attenuation)
        {
            if (Channels < 2 || totalSamples <= 1) return;
            float atten = Math.Clamp(attenuation, 0f, 1f);
            if (atten <= 0.01f) return;

            float midKeep = 1f - 0.88f * atten;
            float sideBoost = 1f + 0.14f * atten;
            float aL = _alphaVocalLow;
            float aH = _alphaVocalHigh;

            for (int i = 0; i + 1 < totalSamples; i += Channels)
            {
                float l = data[i];
                float r = data[i + 1];

                _vLpL += aL * (l - _vLpL);
                _vLpR += aL * (r - _vLpR);
                _vHpL += aH * (l - _vHpL);
                _vHpR += aH * (r - _vHpR);

                float lowL = _vLpL;
                float lowR = _vLpR;
                float bandL = _vHpL - lowL;
                float bandR = _vHpR - lowR;
                float highL = l - _vHpL;
                float highR = r - _vHpR;

                float mid = 0.5f * (bandL + bandR) * midKeep;
                float side = 0.5f * (bandL - bandR) * sideBoost;

                data[i] = lowL + mid + side + highL;
                data[i + 1] = lowR + mid - side + highR;
            }
        }
    }
}
