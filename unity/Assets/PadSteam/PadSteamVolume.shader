// Volumetric Pad Steam - ray-marched puff shader for the Universal Render Pipeline (Unity 6000.6, Direct3D 12).
//
// Every steam puff is one camera-facing quad. For each pixel the shader casts the view ray into a noise-eroded sphere of
// steam, marches through it accumulating density (Beer-Lambert extinction), and at every step marches a short ray towards
// the sun for self-shadowing. The mod supplies, per puff, in the vertex data:
//   POSITION  = puff centre in world space        TEXCOORD0 = quad corner (-1..1)
//   TEXCOORD1 = (radius in metres, random seed)   COLOR     = (light colour from the mod's CPU light march, opacity)
// Scene depth clips the puff where it meets the ground, pad or rocket (needs "Depth Texture" on in the URP asset, which the
// game's own effects already use; if it is missing the puffs just do not clip).
//
// Based on the idea of the KSP1 mod "Volumetric Ground FX" by Warnix (MIT licence), written from scratch for URP.
Shader "VolumetricPadSteam/PadSteamVolume"
{
    Properties
    {
        _Ext ("Extinction (opacity of dense steam)", Float) = 6.5
        _Erosion ("Noise erosion (0 smooth .. 1 very lumpy)", Range(0, 1)) = 0.72
        _NoiseScale ("Billow size (higher = smaller billows)", Float) = 2.3
        _Steps ("Ray steps", Range(6, 32)) = 16
        _LightSteps ("Sun steps", Range(1, 6)) = 3
        _Bright ("Brightness", Float) = 1.0
        _SunDir ("Direction to the sun (world)", Vector) = (0.4, 0.8, 0.3, 0)
        _SunColor ("Sun colour", Color) = (0.55, 0.54, 0.50, 1)
        _AmbColor ("Sky light colour", Color) = (0.72, 0.76, 0.82, 1)
        _SoftDepth ("Clip against scene depth (1 on, 0 off)", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "PadSteam"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Ext;
                float _Erosion;
                float _NoiseScale;
                float _Steps;
                float _LightSteps;
                float _Bright;
                float4 _SunDir;
                float4 _SunColor;
                float4 _AmbColor;
                float _SoftDepth;
            CBUFFER_END

            TEXTURE2D_X(_CameraDepthTexture);
            SAMPLER(sampler_CameraDepthTexture);

            struct Attributes
            {
                float3 center : POSITION;
                float2 corner : TEXCOORD0;
                float2 rs     : TEXCOORD1;   // radius, seed
                float4 color  : COLOR;
            };

            struct Varyings
            {
                float4 posCS  : SV_POSITION;
                float3 posWS  : TEXCOORD0;
                float3 center : TEXCOORD1;
                float2 rs     : TEXCOORD2;
                float4 color  : COLOR;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float R = v.rs.x;
                float3 right = UNITY_MATRIX_V[0].xyz;
                float3 up    = UNITY_MATRIX_V[1].xyz;
                float3 wp = v.center + (right * v.corner.x + up * v.corner.y) * R * 1.12;
                o.posWS = wp;
                o.center = v.center;
                o.rs = v.rs;
                o.color = v.color;
                o.posCS = R > 0.001 ? TransformWorldToHClip(wp) : float4(2, 2, 2, 1);   // unused quads are clipped away
                return o;
            }

            // ---- 3D value noise -------------------------------------------------------------------------------------
            float hash13(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float vnoise(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(hash13(i + float3(0, 0, 0)), hash13(i + float3(1, 0, 0)), f.x),
                                 lerp(hash13(i + float3(0, 1, 0)), hash13(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(hash13(i + float3(0, 0, 1)), hash13(i + float3(1, 0, 1)), f.x),
                                 lerp(hash13(i + float3(0, 1, 1)), hash13(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            float fbm3(float3 p)
            {
                float a = 0.5, s = 0.0;
                s += a * vnoise(p); p = p * 2.03 + 11.7; a *= 0.5;
                s += a * vnoise(p); p = p * 2.01 + 5.3;  a *= 0.5;
                s += a * vnoise(p);
                return s / 0.875;
            }

            // Density of the puff at lp (position in units of the puff radius, centre = 0). 0..1
            float Density(float3 lp, float3 seedOff, bool detail)
            {
                float r = length(lp);
                float shape = saturate(1.0 - r);
                shape = shape * shape * (3.0 - 2.0 * shape);
                float n = detail ? fbm3(lp * _NoiseScale + seedOff) : vnoise(lp * _NoiseScale + seedOff);
                float cut = (1.0 - n) * _Erosion;
                return saturate((shape - cut) / max(1.0 - cut, 0.05));
            }

            float HG(float cosT, float g)
            {
                float g2 = g * g;
                return (1.0 - g2) / (4.0 * 3.14159265 * pow(max(1.0 + g2 - 2.0 * g * cosT, 1e-3), 1.5));
            }

            float4 frag(Varyings i) : SV_Target
            {
                float R = i.rs.x;
                float opacity = i.color.a;
                float3 ro = _WorldSpaceCameraPos;
                float3 rd = normalize(i.posWS - ro);

                // ray / sphere
                float3 oc = ro - i.center;
                float b = dot(oc, rd);
                float cc = dot(oc, oc) - R * R;
                float h = b * b - cc;
                if (h <= 0.0) discard;
                float sh = sqrt(h);
                float t0 = max(-b - sh, _ProjectionParams.y);
                float t1 = -b + sh;

                // clip against what is already in the scene (ground, pad, rocket)
                if (_SoftDepth > 0.5)
                {
                    float2 suv = i.posCS.xy / _ScaledScreenParams.xy;
                    float raw = SAMPLE_TEXTURE2D_X_LOD(_CameraDepthTexture, sampler_CameraDepthTexture, suv, 0).r;
                    float eye = LinearEyeDepth(raw, _ZBufferParams);
                    float3 fwd = -UNITY_MATRIX_V[2].xyz;
                    float sceneT = eye / max(dot(rd, fwd), 0.05);
                    t1 = min(t1, sceneT);
                }
                if (t1 <= t0) discard;

                int steps = (int)clamp(_Steps, 4.0, 32.0);
                int lsteps = (int)clamp(_LightSteps, 1.0, 6.0);
                float dt = (t1 - t0) / steps;
                float dsLocal = dt / R;                                           // step length in units of the radius
                float jitter = frac(52.9829189 * frac(dot(i.posCS.xy, float2(0.06711056, 0.00583715))));
                float3 seedOff = float3(frac(i.rs.y * 0.137) * 40.0, frac(i.rs.y * 0.731) * 40.0, frac(i.rs.y * 0.419) * 40.0);

                float3 sunDir = normalize(_SunDir.xyz);
                float cosT = dot(rd, sunDir);
                float phase = lerp(1.0, saturate(HG(cosT, 0.45) * 4.0 * 3.14159265 * 0.5), 0.5);   // gentle forward scattering

                float T = 1.0;
                float3 col = 0.0;
                [loop]
                for (int k = 0; k < 32; k++)
                {
                    if (k >= steps) break;
                    float t = t0 + (k + jitter) * dt;
                    float3 lp = (ro + rd * t - i.center) / R;
                    float d = Density(lp, seedOff, true) * opacity;
                    if (d > 0.004)
                    {
                        float a = 1.0 - exp(-d * _Ext * dsLocal * 1.6);

                        // march towards the sun through the same puff
                        float tauL = 0.0;
                        [loop]
                        for (int s = 1; s <= 6; s++)
                        {
                            if (s > lsteps) break;
                            float ls = s * (1.0 / lsteps) * 0.9;
                            tauL += Density(lp + sunDir * ls, seedOff, false) * (0.9 / lsteps);
                        }
                        float Tl = exp(-tauL * _Ext * opacity * 0.55);
                        float up = saturate(lp.y * 0.5 + 0.6);                    // crowns catch more sky light
                        float3 amb = _AmbColor.rgb * (0.62 + 0.38 * up);
                        float3 sun = _SunColor.rgb * Tl * phase * 1.6;
                        // multiple scattering lifts the shadowed core so it is grey, not black
                        float3 light = amb + sun + 0.10 * (1.0 - Tl);
                        col += T * a * light;
                        T *= 1.0 - a;
                        if (T < 0.015) break;
                    }
                }

                col *= i.color.rgb * _Bright;                       // inter-puff shading from the mod, time of day, flame glow
                return float4(col, 1.0 - T);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
