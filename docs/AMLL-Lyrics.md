# AMLL native lyric implementation notes

Reference pinned to 4d8e0270e95c49cb061599de9d08ecf93c0147eb (core 0.7.2).
Upstream: https://github.com/amll-dev/applemusic-like-lyrics
Upstream package is AGPL-3.0-only. This change does not bundle or execute upstream JavaScript.
The WPF renderer independently evaluates the described choreography in media time; research snapshots remain in session outputs.

## Ordinary word float
Source: packages/core/src/lyric-player/dom/animation/float/index.ts, createFloatAnimation.
Delay is word.startTime minus line.startTime. Duration is max(1000 ms, word.endTime minus word.startTime).
Main-vocal displacement is -0.05 em (BG -0.10 em); CSS ease-out is cubic-bezier(0,0,0.58,1).
fill: both retains the final displacement. There is no sine return to baseline after an ordinary word.
Native evaluation clamps phase and solves Bezier on its x axis. All already-sung ordinary words remain raised.

## Long notes
Sources: base/line.ts shouldEmphasize and dom/animation/emphasize/index.ts.
Eligibility: CJK words >=1000 ms; other words >=1000 ms and trimmed length 2..7.
Let d=max(1000, word duration). Scale amount = 0.6*f(d/2000), glow parameter = 0.5*f(d/3000), where f(x)=x^3 up to 1 and sqrt(x) above 1.
Last-word multipliers: amount 1.6, glow 1.5, duration 1.2; caps amount 1.2 / glow 0.8.
32 keyframes use two Beziers: (0.2,0.4,0.58,1) for the first half, (0.3,0,0.58,1) reversed for the second.
Scale is 1+weight*0.1*amount. Each character is delayed by d/2.5/characterCount.
Float lasts 1.4*d with Y=-(sin(pi*x)*0.05+x*0.05) em, sampled at the same 32 offsets. Its endpoint is again -0.05 em.
Glow radius=min(0.3,glow*0.3) em, alpha=weight*glow. Native Gaussian alpha images are cached per emphasized glyph, not recomputed per frame.
There is no independent periodic fake breathing oscillator; the long-note envelope produces the expansion/settling.

## Gradient mask
Sources: dom/animation/mask/{utils,animator-web,animator-calc}.ts.
Default fade width=0.5*word height. Active alpha endpoints are 1 and 0.4.
Web animator accumulates measured text width through actual timed intervals, stays stationary in gaps, and adds 1.5 fade widths to the first word and 0.5 to the last.
Native rendering uses that cumulative frontier with per-glyph alpha-gradient ink, avoiding one offscreen opacity-mask surface per word.
Native clipping is the single-line viewport; long lines pan toward the real frontier.
Ruby/BG tracks are not fabricated: the existing media input supplies a single primary line without ruby/background-vocal metadata.

## Line lifecycle and synchronization
Source: dom/lyric-line.ts enable/disable/resume/pause; base/index.ts syncTime; base/timeline.ts.
Enable sets animation.currentTime to absolute media time minus line start, resets rate and pauses completed animations.
Disable reverses float to its baseline; glow settles to its nearest boundary within a 250ms upper bound without replaying its peak.
The existing one-line native host keeps the active sentence until the next real line starts, then replaces the line; there is no old sentence overlaid in the same slot.
Absolute SMTC/native media position plus monotonic elapsed time and playback rate drive all phases. Pause freezes; seek directly recomputes; hidden/unloaded controls unsubscribe from composition rendering.
The native implementation does not replay an arbitrary animation from zero when returning from hidden state or seeking.

## Timing data
YRC and enhanced LRC use true word timestamps. Ordinary LRC remains line-only, with no equal word subdivision.
NetEase v1 lyric endpoint is queried with yv/ytv/yrv=0, bounded 256KiB, same fixed official host and timeout; existing LRCLIB fallback remains.
A real response for song 1878313261 returned YRC; a second tested song returned line-only LRC. Per-word coverage therefore depends on the source song.

## Scope
Existing WPF card, shared controls and 4x7 size are retained. Only internal music arrangement, lyric module and requested album adornments change. No WebView2 or browser dependency is introduced.
