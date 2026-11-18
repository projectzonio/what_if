using System;

namespace NightRacer.Flight
{
    /// <summary>
    /// Unity-free US-1976 / ISA standard atmosphere up to 86 km geometric/geopotential altitude,
    /// smoothly tapering density to 0 at 120 km (reusable by RG-190 orbital reentry).
    /// Layers: 0, 11, 20, 32, 47, 51, 71, 86 km.
    /// </summary>
    public static class Atmosphere
    {
        public const double SeaLevelDensity = 1.225;
        public const double SeaLevelPressure = 101325.0;
        public const double SeaLevelTemperature = 288.15;
        public const double Gravity0 = 9.80665;
        public const double GasConstantAir = 287.05287;
        public const double GammaAir = 1.4;
        public const double EarthRadiusM = 6356766.0;
        public const double ZeroDensityAltitudeM = 120000.0;

        static readonly double[] BaseAltM = { 0.0, 11000.0, 20000.0, 32000.0, 47000.0, 51000.0, 71000.0, 86000.0 };
        static readonly double[] LapseKPerM = { -0.0065, 0.0, 0.0010, 0.0028, 0.0, -0.0028, -0.0020 };
        static readonly double[] BaseTempK;
        static readonly double[] BasePressPa;

        static Atmosphere()
        {
            int n = BaseAltM.Length;
            BaseTempK = new double[n];
            BasePressPa = new double[n];
            BaseTempK[0] = SeaLevelTemperature;
            BasePressPa[0] = SeaLevelPressure;

            for (int i = 0; i < n - 1; i++)
            {
                double dh = BaseAltM[i + 1] - BaseAltM[i];
                double l = LapseKPerM[i];
                double t0 = BaseTempK[i];
                double p0 = BasePressPa[i];
                if (Math.Abs(l) > 1e-12)
                {
                    double t1 = t0 + l * dh;
                    BaseTempK[i + 1] = t1;
                    BasePressPa[i + 1] = p0 * Math.Pow(t1 / t0, -Gravity0 / (GasConstantAir * l));
                }
                else
                {
                    BaseTempK[i + 1] = t0;
                    BasePressPa[i + 1] = p0 * Math.Exp(-Gravity0 * dh / (GasConstantAir * t0));
                }
            }
        }

        /// <summary>Computes density, temperature, pressure and speed of sound at geometric altitude (m).</summary>
        public static AtmosphereSample Sample(double altitudeM)
        {
            if (altitudeM >= ZeroDensityAltitudeM)
            {
                return new AtmosphereSample
                {
                    AltitudeM = altitudeM,
                    TemperatureK = BaseTempK[BaseTempK.Length - 1],
                    PressurePa = 0.0,
                    DensityKgM3 = 0.0,
                    SpeedOfSoundMs = Math.Sqrt(GammaAir * GasConstantAir * BaseTempK[BaseTempK.Length - 1]),
                    DensityRatio = 0.0
                };
            }

            double h = Math.Max(-5000.0, altitudeM);
            // Convert geometric altitude to geopotential altitude inside the 0..86 km table
            double hGp = h >= 0.0 ? (EarthRadiusM * h / (EarthRadiusM + h)) : h;
            double topGp = BaseAltM[BaseAltM.Length - 1];

            double tempK, pressPa, rho;
            if (hGp <= topGp)
            {
                int idx = 0;
                for (int i = 0; i < LapseKPerM.Length; i++)
                {
                    if (hGp >= BaseAltM[i]) idx = i;
                }
                double dh = hGp - BaseAltM[idx];
                double l = LapseKPerM[idx];
                double t0 = BaseTempK[idx];
                double p0 = BasePressPa[idx];
                if (Math.Abs(l) > 1e-12)
                {
                    tempK = t0 + l * dh;
                    pressPa = p0 * Math.Pow(tempK / t0, -Gravity0 / (GasConstantAir * l));
                }
                else
                {
                    tempK = t0;
                    pressPa = p0 * Math.Exp(-Gravity0 * dh / (GasConstantAir * t0));
                }
                rho = pressPa / (GasConstantAir * tempK);
            }
            else
            {
                // Thermosphere bridge 86 km .. 120 km: exponential scale height with smooth cutoff at 120 km
                double tTop = BaseTempK[BaseTempK.Length - 1];
                double pTop = BasePressPa[BasePressPa.Length - 1];
                double rhoTop = pTop / (GasConstantAir * tTop);
                double alt86Geom = topGp * EarthRadiusM / (EarthRadiusM - topGp);
                double dh = Math.Max(0.0, h - alt86Geom);
                double span = Math.Max(1.0, ZeroDensityAltitudeM - alt86Geom);
                double fade = Math.Max(0.0, 1.0 - Math.Pow(dh / span, 4.0));
                const double scaleH = 5600.0;
                double decay = Math.Exp(-dh / scaleH) * fade;
                tempK = tTop + dh * 0.004;
                pressPa = pTop * decay;
                rho = rhoTop * decay;
            }

            return new AtmosphereSample
            {
                AltitudeM = altitudeM,
                TemperatureK = tempK,
                PressurePa = pressPa,
                DensityKgM3 = rho,
                SpeedOfSoundMs = Math.Sqrt(GammaAir * GasConstantAir * tempK),
                DensityRatio = rho / SeaLevelDensity
            };
        }
    }
}
