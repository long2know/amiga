// CRT scanlines + shadow mask applied on top of an already upscaled image (Filter = xBRZ/ScaleFX/omniScale/Smooth
// with "CRT scanlines" on). The scanline profile and the shadow mask are taken from crt-lottes.glsl
// (PUBLIC DOMAIN CRT STYLED SCAN-LINE SHADER by Timothy Lottes, libretro port); the scanlines follow the
// original 200-line grid (OrigTextureSize) while the colour comes from the upscaled input (sampled bilinear).

#pragma parameter hardScan "hardScan" -6.0 -20.0 0.0 1.0
#pragma parameter maskDark "maskDark" 0.6 0.0 2.0 0.1
#pragma parameter maskLight "maskLight" 1.4 0.0 2.0 0.1
#pragma parameter shadowMask "shadowMask" 2.0 0.0 4.0 1.0
#pragma parameter brightBoost "brightness boost" 1.25 0.0 2.0 0.05

#if defined(VERTEX)

#if __VERSION__ >= 130
#define COMPAT_VARYING out
#define COMPAT_ATTRIBUTE in
#else
#define COMPAT_VARYING varying
#define COMPAT_ATTRIBUTE attribute
#endif

COMPAT_ATTRIBUTE vec4 VertexCoord;
COMPAT_ATTRIBUTE vec4 TexCoord;
COMPAT_VARYING vec4 TEX0;
uniform mat4 MVPMatrix;

void main()
{
    gl_Position = MVPMatrix * VertexCoord;
    TEX0.xy = TexCoord.xy;
}

#elif defined(FRAGMENT)

#ifdef GL_ES
precision highp float;
#define COMPAT_PRECISION highp
#else
#define COMPAT_PRECISION
#endif

#if __VERSION__ >= 130
#define COMPAT_VARYING in
#define COMPAT_TEXTURE texture
out vec4 FragColor;
#else
#define COMPAT_VARYING varying
#define FragColor gl_FragColor
#define COMPAT_TEXTURE texture2D
#endif

uniform sampler2D Texture;
uniform COMPAT_PRECISION vec2 OrigTextureSize;
COMPAT_VARYING vec4 TEX0;

#ifdef PARAMETER_UNIFORM
uniform COMPAT_PRECISION float hardScan;
uniform COMPAT_PRECISION float maskDark;
uniform COMPAT_PRECISION float maskLight;
uniform COMPAT_PRECISION float shadowMask;
uniform COMPAT_PRECISION float brightBoost;
#else
#define hardScan -6.0
#define maskDark 0.6
#define maskLight 1.4
#define shadowMask 2.0
#define brightBoost 1.25
#endif

vec3 ToLinear(vec3 c) { return pow(c, vec3(2.2)); }
vec3 ToSrgb(vec3 c) { return pow(c, vec3(1.0 / 2.2)); }

float Gaus(float pos, float scale) { return exp2(scale * pos * pos); }

// Sum of the three nearest scanlines' weights (crt-lottes Scan()).
float Scanlines(float y)
{
    float p = y * OrigTextureSize.y;
    float dst = -((p - floor(p)) - 0.5);
    return Gaus(dst - 1.0, hardScan) + Gaus(dst, hardScan) + Gaus(dst + 1.0, hardScan);
}

// crt-lottes Mask(), aperture grille (2) and stretched VGA (3) variants.
vec3 Mask(vec2 pos)
{
    vec3 mask = vec3(maskDark);
    if (shadowMask == 2.0) pos.x = fract(pos.x * 0.333333333);
    else if (shadowMask == 3.0) { pos.x += pos.y * 3.0; pos.x = fract(pos.x * 0.166666666); }
    else return vec3(1.0);
    if (pos.x < 0.333) mask.r = maskLight;
    else if (pos.x < 0.666) mask.g = maskLight;
    else mask.b = maskLight;
    return mask;
}

void main()
{
    vec3 c = ToLinear(brightBoost * COMPAT_TEXTURE(Texture, TEX0.xy).rgb);
    c *= Scanlines(TEX0.y);
    if (shadowMask > 0.0) c *= Mask(gl_FragCoord.xy * 1.000001);
    FragColor = vec4(ToSrgb(clamp(c, 0.0, 1.0)), 1.0);
}
#endif
