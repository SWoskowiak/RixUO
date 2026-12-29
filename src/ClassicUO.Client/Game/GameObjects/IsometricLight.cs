// SPDX-License-Identifier: BSD-2-Clause

using Microsoft.Xna.Framework;

namespace ClassicUO.Game.GameObjects
{
    internal sealed class IsometricLight
    {
        private float _height = -0.75f;
        private int _overall = 9, _realOveall = 9;
        private int _personal = 9, _realPersonal = 9;

        public int Personal
        {
            get => _personal;
            set
            {
                _personal = value;
                Recalculate();
            }
        }

        public int Overall
        {
            get => _overall;
            set
            {
                _overall = value;
                Recalculate();
            }
        }

        public float Height
        {
            get => _height;
            set
            {
                _height = value;
                Recalculate();
            }
        }

        public int RealPersonal
        {
            get => _realPersonal;
            set
            {
                _realPersonal = value;
                Recalculate();
            }
        }

        public int RealOverall
        {
            get => _realOveall;
            set
            {
                _realOveall = value;
                Recalculate();
            }
        }

        public float IsometricLevel { get; private set; }

        /// <summary>The part of <see cref="IsometricLevel"/> that is the hour's light, and the part the character sees by (night sight).</summary>
        public float SkyLevel => (32 - (HasTimeOfDayOverride ? _timeOfDayLevel : Overall)) * 0.03125f;
        public float PersonalLevel => HasTimeOfDayOverride ? 0f : Personal * 0.03125f;

        public Vector3 IsometricDirection { get; } = new Vector3(-1.0f, -1.0f, .5f);

        private int _timeOfDayLevel = -1;

        /// <summary>
        /// Overall light level forced by the time-of-day preview, or -1 when the preview is off.
        /// Server light packets keep updating <see cref="Overall"/> and <see cref="Personal"/>
        /// underneath, so turning the preview off restores them immediately.
        /// </summary>
        public int TimeOfDayLevel
        {
            get => _timeOfDayLevel;
            set
            {
                _timeOfDayLevel = value < 0 ? -1 : value > 0x1E ? 0x1E : value;
                Recalculate();
            }
        }

        public bool HasTimeOfDayOverride => _timeOfDayLevel >= 0;

        private void Recalculate()
        {
            if (HasTimeOfDayOverride)
            {
                IsometricLevel = (32 - _timeOfDayLevel) * 0.03125f;

                return;
            }

            int reverted = 32 - Overall; //if overall is 0, we have MAXIMUM light, if 30, we have the MINIMUM light, so 30 is the max, but we must have some remainder for visibility

            float current = Personal > reverted ? Personal : reverted;
            IsometricLevel = current * 0.03125f;
        }
    }
}