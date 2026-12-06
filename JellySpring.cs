using System;

namespace MilkFrog
{
    internal struct JellyPreset
    {
        public string Name;
        public float SquashStiffness;
        public float SquashDamping;
        public float TiltStiffness;
        public float TiltDamping;
        public float InitialDip;
        public float HitVelocity;
        public float TiltImpulse;

        public JellyPreset(
            string name,
            float squashStiffness,
            float squashDamping,
            float tiltStiffness,
            float tiltDamping,
            float initialDip,
            float hitVelocity,
            float tiltImpulse)
        {
            Name = name;
            SquashStiffness = squashStiffness;
            SquashDamping = squashDamping;
            TiltStiffness = tiltStiffness;
            TiltDamping = tiltDamping;
            InitialDip = initialDip;
            HitVelocity = hitVelocity;
            TiltImpulse = tiltImpulse;
        }

        public static readonly JellyPreset[] All = new[]
        {
            new JellyPreset("清脆快弹 (~0.45s)", 760f, 12.2f, 520f, 11.5f, -0.32f, -4.8f, 130f),
            new JellyPreset("标准果冻 (~0.9s)",  260f,  6.8f, 200f,  6.2f, -0.22f, -5.8f, 105f),
            new JellyPreset("软糯慢弹 (~1.5s)",  130f,  4.4f, 110f,  4.0f, -0.18f, -4.6f,  85f),
            new JellyPreset("超Q久晃 (~2.2s)",   160f,  2.6f, 130f,  2.5f, -0.20f, -5.2f,  95f),
        };
    }

    /// <summary>
    /// Underdamped harmonic oscillator that drives jelly-like squash, stretch, and tilt.
    /// Zero heap allocations per step; automatically settles so rendering can sleep at 0% CPU.
    /// </summary>
    internal sealed class JellySpring
    {
        private const float MaxSubStep = 0.008f;
        private const float SettlePosEps = 0.0005f;
        private const float SettleVelEps = 0.002f;

        private JellyPreset _preset;
        private float _squash;      // Displacement of ScaleY from 1.0 (negative = squashed flat)
        private float _squashVel;

        private float _tilt;        // Degrees
        private float _tiltVel;

        public float ScaleX { get; private set; }
        public float ScaleY { get; private set; }
        public float TiltDegrees { get { return _tilt; } }

        public bool IsSettled { get; private set; }

        public JellySpring()
        {
            _preset = JellyPreset.All[1]; // Default: 标准果冻
            ScaleX = 1f;
            ScaleY = 1f;
            IsSettled = true;
        }

        public void ApplyPreset(JellyPreset preset)
        {
            _preset = preset;
        }

        /// <summary>
        /// Immediately interrupts current motion and applies a jelly squash impulse.
        /// hitOffsetX is in [-1, 1] relative to pet center.
        /// </summary>
        public void TriggerSquash(float hitOffsetX)
        {
            // Interrupt any upward rebound and drive a deep, juicy downward squish
            _squash = Clamp(Math.Min(_preset.InitialDip, _squash + _preset.InitialDip * 0.7f), -0.58f, 0.30f);
            _squashVel = _preset.HitVelocity;

            // Directional wobble based on where the pet was poked
            float clampedX = Clamp(hitOffsetX, -1f, 1f);
            _tiltVel = Clamp(_tiltVel + clampedX * _preset.TiltImpulse, -160f, 160f);

            UpdateDerivedScales();
            IsSettled = false;
        }

        /// <summary>
        /// Gentle soft landing wobble after dragging the pet.
        /// </summary>
        public void TriggerDropBounce()
        {
            _squash = Clamp(Math.Min(-0.10f, _squash - 0.06f), -0.30f, 0.20f);
            _squashVel = -1.2f;
            UpdateDerivedScales();
            IsSettled = false;
        }

        public void Step(float deltaSeconds)
        {
            if (IsSettled)
            {
                return;
            }

            // Clamp huge frame spikes (e.g. system sleep/resume)
            float remaining = Math.Min(deltaSeconds, 0.05f);
            while (remaining > 0f)
            {
                float dt = remaining > MaxSubStep ? MaxSubStep : remaining;
                remaining -= dt;

                // Semi-implicit Euler integration
                float squashAcc = -_preset.SquashStiffness * _squash - _preset.SquashDamping * _squashVel;
                _squashVel += squashAcc * dt;
                _squash += _squashVel * dt;

                float tiltAcc = -_preset.TiltStiffness * _tilt - _preset.TiltDamping * _tiltVel;
                _tiltVel += tiltAcc * dt;
                _tilt += _tiltVel * dt;
            }

            // Keep deformations within cute bounds (deep pancake squish allowed!)
            _squash = Clamp(_squash, -0.64f, 0.42f);
            _tilt = Clamp(_tilt, -22f, 22f);

            if (Math.Abs(_squash) < SettlePosEps &&
                Math.Abs(_squashVel) < SettleVelEps &&
                Math.Abs(_tilt) < 0.03f &&
                Math.Abs(_tiltVel) < 0.1f)
            {
                _squash = 0f;
                _squashVel = 0f;
                _tilt = 0f;
                _tiltVel = 0f;
                IsSettled = true;
            }

            UpdateDerivedScales();
        }

        private void UpdateDerivedScales()
        {
            // Area-preserving squash & stretch: when flattened, bulge horizontally
            float sy = 1f + _squash;
            if (sy < 0.36f) sy = 0.36f;
            float sx = 1f / (float)Math.Sqrt(sy);

            ScaleY = sy;
            ScaleX = sx;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
