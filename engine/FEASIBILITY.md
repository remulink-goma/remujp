# phase_limiter (ai-mastering) Android feasibility — 2026-12-22 (updated, final)

Question: can the mastering engine bundled with REMUJP VOL/CUT as
`phaselimiter/` (ai-mastering's phase_limiter, mastering5 mode) be compiled
and run on Android (arm64), how close is its output to the Windows engine,
and how fast is it?

## Verdict: FEASIBLE — the port builds, runs, and is numerically equivalent

- The engine **cross-compiles for Android arm64-v8a** (NDK r28b, API 26,
  fully static executable, 3.9 MB stripped) after substituting the Intel IPP
  DSP/FFT backend with **PocketFFT** and a handful of small, logged patches.
- The Android binary **executes correctly under qemu-aarch64**: its built-in
  DFT self-test passes (one sample of 12,345 marginally over the strict
  1e-6 print threshold at 1.04e-6 — float noise, see below) and full
  mastering5 runs proceed through every pipeline stage (input decode →
  pre-compression → mastering optimisation → phase limiting).
- **Numerical equivalence is proven at production settings** (45 s file,
  VOL's exact args, 40,000 evals): the PocketFFT build's output vs the
  Intel IPP build's output of the identical source — correlation
  **1.00000000**, max difference **1 int16 LSB**, RMS difference 0.21 LSB,
  95.8 % of samples bit-identical, both outputs **−7.95 LUFS / true peak
  −0.00 dB** (input: −11.57 LUFS / −2.86 dBTP). The Android build is the
  same PocketFFT code, so this equivalence carries to it; a full
  40,000-eval run *under qemu emulation* was not practical on this VM
  (see Timing), which is why the decisive end-to-end run is the user's
  phone test with the trial APK below.
- A phone-testable artifact exists: **Android版 REMUJP VOL （試作） APK**
  (`~/workspace/practice-audio/android-vol/REMUJP_VOL-android-trial.apk`,
  4.8 MB, debug-signed) — file pick → 音量調整 (−14 LUFS) or マスタリング
  (ported engine, mastering5 / −9) → save/play. Nothing has been
  published or pushed anywhere; the user installs and tests it himself.

The two blockers recorded in the first version of this document are both
resolved: (1) the user explicitly approved building and running the
phaselimiter source (2026-12-22 20:55 JST, 「phaselimiterのソースのビルド
と実行を許可する」); (2) the IPP backend was substituted as described here.

## The FFT/DSP substitution

All IPP use in the engine is confined to `deps/bakuage`:

| File | IPP content | Portable replacement |
|---|---|---|
| `src/dft.cpp` (806 lines) | FFT/DCT via ipps DFT | `src/dft_portable.cpp` — PocketFFT (`deps/pocketfft/pocketfft_hdronly.h`, single header, from the SciPy v1.11.4 tag; upstream GitLab is bot-walled) |
| `src/vector_math.cpp` (642 lines) | ipps vector ops | `src/vector_math_portable.cpp` — plain loops for every specialisation; float reductions accumulate in double, matching IPP behaviour |
| `src/fir_filter4.cpp` (141 lines) | ipps FIR | `src/fir_filter4_portable.cpp` — polyphase multirate FIR, same shape as the repo's own Accelerate version |
| `include/bakuage/dsp.h` | IPP init | PocketFFT branch: no IPP include, prints `DSP backend: PocketFFT (portable)` |
| `src/window_func.cpp` | IPP code entirely inside `#if 0` | include guard only |

Backend selection is a new CMake option `PHASELIMITER_USE_POCKETFFT`
(3-way source selection in the root `CMakeLists.txt`, next to the existing
Accelerate path). The repo's own macOS/Accelerate backend served as the
semantic reference: unnormalised transforms both ways, CCS/Perm/Pack
layouts defined over the full complex spectrum, orthonormal DCT-II via
even extension.

**The one real bug found and fixed during the port:**
`VectorMulPermInplace` — a naive element-wise float product is wrong for
the Perm layout. Correct semantics (as in ippsMulPerm and the Accelerate
code): Perm slots 0 (DC) and 1 (Nyquist) multiply as real scalars; the
remaining complex elements multiply as complex numbers. Before the fix the
mastering objective came out exactly 0 and the output was decorrelated
from the IPP output (corr 0.029); after the fix, corr 1.00000000.

**DFT self-test note:** `audio_analyzer --mode=dft_test` (odd length
12,345, CCS round-trip) passes silently on both host backends. On the
Android/qemu build it prints exactly one line — sample 2713, round-trip
error 1.03712e-06 against the test's strict 1e-6 *print* threshold
(expected 0.9, got 0.899999). This is float-arithmetic noise (FMA
contraction differences on NEON), not a defect: 1 sample in 12,345, 4 %
over an arbitrary print threshold.

## The cache problem (important porting finding)

The shipped `sound_quality2_cache` (20,110,564 B) is a **Boost binary
archive written on Windows** and **cannot be read by any LP64 build**:

- Boost 1.74 readers: "unsupported version" (archive version byte is 19;
  the Windows build used Boost 1.82).
- Boost 1.82 on Linux: `incompatible native format - size of long`
  (Windows LLP64 long = 4 B vs Linux/Android LP64 long = 8 B).

So a port must **regenerate the cache** (or change the format). The
regenerated cache used everywhere in this proof was produced by the
repo's own flow:

```
audio_analyzer --mode=sound_quality2_preparation \
  --analysis_data_dir=<repo>/resource/analysis_data   # 568 JSON files
```

→ `results/sound_quality2_cache_linux` (1,400,884 B). Caveat: this is a
**smaller neighbour model** than the 20 MB production cache (the shipped
cache was evidently built from a larger analysis set than the 568 JSONs
in the repo). All non-Windows comparison runs in this proof share this
one regenerated cache, so backend differences are isolated; absolute
mastering quality on Android vs the Windows bundle may differ slightly
until a full-size cache is regenerated from the complete analysis data.
The trial APK ships the regenerated cache.

## Equivalence evidence (45 s stereo 44.1 kHz test file, VOL's exact args)

All outputs: **−7.95 LUFS integrated, −0.00 dB true peak** (input
−11.57 LUFS / −2.86 dBTP), 1,984,500 frames, seed 1, de_prmm.

| Comparison | Correlation | Max diff | RMS diff | Bit-identical |
|---|---|---|---|---|
| IPP build vs PocketFFT build, 40,000 evals | 1.00000000 | 1 LSB | 0.21 LSB | 95.8 % |
| PocketFFT 1,000 vs 40,000 evals | 1.00000000 | 1 LSB | 0.10 LSB | 99.0 % |
| Any two runs across all builds/settings | 1.00000000 | ≤ 3 LSB | ≤ 0.31 LSB | ≥ 90.5 % |

Analysis script: `analyze.py` in this directory; outputs in `results/`.

## Timing (this VM: 1.5 shared vCPUs, heavily throttled — indicative only)

| Run | Wall time |
|---|---|
| Host IPP build, 40,000 evals (native x86-64 Linux) | **50 s** |
| Host PocketFFT build, 40,000 evals (native) | **277 s** |
| Host PocketFFT build, 1,000 evals (native, lightened) | **262 s** |
| Android build under qemu-aarch64, 40,000 evals | not completed: progression 0.349 of the mastering stage after ~36 min; stopped |
| Android build under qemu-aarch64, 1,000 evals (45 s / 10 s files) | not completed: progression ≈ 0.31–0.39 after 12–17 min; stopped |

Findings:

1. **PocketFFT is ~5.5× slower than IPP on this workload on x86-64**
   (277 s vs 50 s). PocketFFT has NEON code paths, so the gap on a real
   arm64 phone should be narrower, but a several-fold slowdown vs the
   Windows/IPP build is the honest expectation. On a modern phone the
   standard 45 s / 40,000-eval job is therefore plausibly a
   **several-minutes** job, not a several-seconds one.
2. **Lightening the eval count barely helps**: 40,000 → 1,000 evals
   saved only ~5 % of wall time (277 s → 262 s), because the fixed
   stages (per-band mastering iterations, phase limiting with
   max_iter1 100 / max_iter2 400, resampling) dominate — and, per the
   table above, the 1,000-eval output is audibly identical anyway
   (corr 1.00000000). If phone load must come down, the levers are the
   fixed iteration counts and problem size, not the eval count.
3. **qemu-user numbers are not device numbers.** Under qemu on this
   throttled VM the mastering stage ran roughly two orders of magnitude
   slower than native and full runs were not practical; that is an
   emulation artefact (the shipped Windows exe under Wine also hangs at
   startup on this VM — 0 % CPU, no output, two attempts — so no Wine
   baseline was obtainable either; equivalence rests on the native IPP
   build of the identical source). Real-device timing is exactly what
   the trial APK is for.

## Build recipe (reproduced from scratch in this run)

Work copies and logs: `work/`, `logs/` in this directory. The pristine
upstream clone `~/workspace/practice-audio/phaselimiter-proto/` was not
modified; all work is in `work/phaselimiter/`.

Dependencies (all cross-built for arm64-v8a, API 26, static):

- **Boost 1.82.0** via b2 (`toolset=clang-android`, config in
  `work/boost-android-config.jam`): filesystem, serialization, system,
  iostreams, math_tr1/c99, atomic, wserialization, regex.
  iostreams needs `-sNO_BZIP2=1` (no engine code uses iostreams filters;
  bzip2 headers don't exist for the target). Boost must be found by
  CMake in **module mode** (`Boost_INCLUDE_DIR`/`Boost_LIBRARY_DIR`):
  the b2-installed CMake config package reports FOUND under the NDK
  toolchain but creates no targets.
- **oneTBB 2021.13.1, libsndfile 1.2.2** (external libs off),
  **libpng 1.6.43, libjpeg-turbo 3.0.3, zlib 1.3.1** via CMake with the
  NDK toolchain file into `work/prefix-android-deps`
  (`build-android-deps.sh`). zlib must be forced to the static build
  (`ZLIB_LIBRARY*` cache vars) or the link picks the sysroot's shared
  libz, which a static link rejects.
- **Armadillo**: headers only (10.1.2, reused from the proto build's
  dependency tree), `-DARMA_DONT_USE_SUPERLU`.
- **OpenMP**: CMake's FindOpenMP fails under the NDK toolchain here;
  pre-seed `OpenMP_CXX_FLAGS=-fopenmp`, `OpenMP_CXX_LIB_NAMES=omp`,
  `OpenMP_omp_LIBRARY=<NDK>/lib/clang/19/lib/linux/aarch64/libomp.a`.
- Engine configure adds `-DPHASELIMITER_USE_POCKETFFT=ON`,
  `-DPHASELIMITER_WARNINGS_AS_ERRORS=OFF` (Boost 1.82 Math emits a
  `#warning` that the project's default `-Werror` rejects), and
  `-DCMAKE_EXE_LINKER_FLAGS="-static -Wl,-z,max-page-size=16384"`
  (fully static executable; 16 KB page-size ready).
- **ffmpeg helper**: the engine shells out to ffmpeg for input
  conversion *and* final output encoding (even for WAV output). Two
  arm64 builds were made from FFmpeg 9.1:
  - a **fully static** minimal build (WAV/PCM only) that qemu-user can
    exec — used for the qemu runs (`results/ffmpeg-arm-static`);
  - a **device build** for the APK (`libffmpeg.so`, 5.2 MB PIE,
    `/system/bin/linker64`): the same component set as VOL's Windows
    ffmpeg (mov/matroska/avi/wav/mp3/flac/ogg/aac demuxers, broad audio
    decoders, AAC/PCM encoders, mp4/matroska/webm/wav muxers) **plus**
    the `loudnorm` and `volume` filters VOL's level mode needs; no
    libx264 → the build stays **LGPL**.

### Complete patch list vs upstream (fce6f4e)

Modified (6 files):

- `CMakeLists.txt` — `option(PHASELIMITER_USE_POCKETFFT)` + 3-way DSP
  source selection.
- `cmake/Dependencies.cmake` — skip `find_package(IPP)` under the
  option; empty DSP library; add `deps/pocketfft` include dir.
- `cmake/ProjectOptions.cmake` — non-Apple arm64 branch selects
  `SIMDPP_ARCH_ARM_NEON` instead of `FATAL_ERROR`; defines
  `BAKUAGE_USE_POCKETFFT`.
- `deps/bakuage/include/bakuage/dsp.h` — PocketFFT branch (no IPP
  include/init).
- `deps/bakuage/src/window_func.cpp` — include guard for the
  `#if 0`-ed IPP block.
- `deps/bakuage/src/stacktrace.cpp` — on `__ANDROID__`, the crash
  stack-trace printer is a no-op like the Windows build (bionic has no
  `execinfo.h` backtrace(); the platform's tombstone/logcat covers it).

Added (4 files):

- `deps/bakuage/src/dft_portable.cpp`
- `deps/bakuage/src/vector_math_portable.cpp`
- `deps/bakuage/src/fir_filter4_portable.cpp`
- `deps/pocketfft/pocketfft_hdronly.h` (PocketFFT, BSD 3-Clause)

Runtime environment notes (found by running): the engine's
`boost::filesystem::temp_directory_path()` resolves to `/data/local/tmp`
in a bionic Boost build — the APK wrapper sets `TMPDIR` to the app's
cache dir. Under qemu the same fix applies.

## The trial APK — Android版 REMUJP VOL （試作）

Per the user's framing (2026-12-22 23:12), the public artifact this
leads to is **Android版 REMUJP VOL**, with the ported engine as an
internal component — not a standalone phaselimiter product.

- Location: `~/workspace/practice-audio/android-vol/`
  (`REMUJP_VOL-android-trial.apk`, 4,838,232 B, sha256
  `6fd72fcf4a36f2dfc9640ddf2041c7ab672add6875fc76b73d3c4de02091a777`,
  debug-signed with the trial keystore in that folder).
- Built with the CUT trial's Gradle-free scaffolding pattern
  (javac + d8 + aapt2 + zipalign + apksigner; toolchain shared from
  `~/workspace/practice-audio/android/toolchain/`). The CUT trial itself
  was not modified.
- Contents: `lib/arm64-v8a/libphaselimiter.so` (the static engine,
  3.9 MB), `lib/arm64-v8a/libffmpeg.so` (device ffmpeg above),
  `assets/sound_quality2_cache` (regenerated cache), licence asset.
- UI (single Activity, SAF only, no storage/network permissions):
  ファイルを選ぶ → 音量調整 (−14 LUFS, loudnorm measure → fixed gain,
  true-peak ceiling 0 dB; Windows VOL's L/R balance correction omitted
  in the trial) or マスタリング (engine with VOL's exact Windows args;
  WAV out, plus an MP4 mux when the input has video) → 実行 (log view) →
  結果を保存 (SAF) / 再生.
- Untested on a real device by construction — the user's phone test is
  the gate. Known device-side risks: executing the static engine from
  `nativeLibraryDir` (same mechanism the CUT trial uses for its PIE
  binaries), TBB thread behaviour under Android's scheduler, and total
  runtime/thermals at production settings (see Timing).

## Fork publication — options (decision is the user's, later)

What changed vs upstream is exactly the patch list above: the
IPP→PocketFFT backend substitution (3 new source files + 1 vendored
header), the build-system option that selects it, and one Android
no-op (stacktrace). The ported tree at `work/phaselimiter/` is a clean,
self-contained copy of upstream fce6f4e with those changes; the upstream
MIT licence and copyright notices are intact (`LICENSE`,
Copyright (c) 2020 Shin Fukuse).

Two publication shapes, neutrally:

1. **Engine source inside the REMUJP VOL GitHub repo** (e.g. an
   `engine/` subtree next to the VOL source, with the upstream LICENSE
   and a CHANGES note listing the substitution). One repo to maintain;
   the port is discoverable only by VOL's audience; upstream attribution
   travels with the subtree. VOL's Releases then carry the Windows zip
   and the Android APK side by side, as the user described.
2. **A separate GitHub fork of ai-mastering/phaselimiter** (fork
   button / same history, with the port as commits on top). Maximally
   discoverable and reusable by others; clearly attributed upstream;
   but a second repo to keep, and it presents the port as a
   phaselimiter project rather than as a VOL component.

Either way: keep upstream's MIT LICENSE at the tree root, keep the
bundled `licenses/` notices, and state the backend substitution in the
README. Nothing has been published or pushed; no account was touched.

## Licence inventory

The engine itself is **MIT** (phaselimiter, Copyright (c) 2020 Shin
Fukuse). Everything else bundled, with terms that differ from MIT:

| Component | Licence | Notes |
|---|---|---|
| Intel IPP | Intel proprietary (Simplified Software License) | **Removed by this port** — the reason the port exists |
| PocketFFT | BSD 3-Clause | the substitute backend |
| Boost | Boost Software License 1.0 | |
| Eigen | **MPL 2.0** | copyleft at file level |
| libsndfile | **LGPL 2.1+** | |
| libcmaes | **LGPL 2.1+ / GPL dual** (per upstream `licenses/libcmaes.txt`) | only used by the optional `cmaes` algorithm; VOL defaults use `de_prmm` |
| CImg | **CeCILL-C** | used by support tools (audio_visualizer), not the mastering path |
| FFmpeg (APK helper) | **LGPL 2.1+** | built without GPL parts (no libx264) |
| oneTBB | Apache 2.0 | |
| Armadillo | Apache 2.0 | headers only |
| optim | Apache 2.0 | the de_prmm solver VOL uses |
| hnswlib | Apache 2.0 | |
| libjpeg-turbo | IJG + BSD 3-Clause + zlib | |
| libpng | PNG Reference Library License | |
| zlib | zlib License | |
| gflags | BSD 3-Clause | |
| picojson | BSD 2-Clause | |
| libsimdpp | Boost Software License 1.0 | |

No GPL-only component is required by the ported engine or the trial
APK as built. (The Windows bundle's licence folder also lists LAME and
zstd/libbz2 from the full-featured Windows ffmpeg/IPP build; neither is
used by this port or the APK.)

## What a real (product) Android VOL would still need

- The user's phone test of the trial APK, then iteration on whatever
  it surfaces (runtime, thermals, any device-specific exec/threading
  issues).
- A full-size `sound_quality2_cache` regenerated from the complete
  analysis data (the shipped 20 MB cache cannot be converted; the
  analysis JSONs in the repo produce the smaller model used here).
- A foreground service for the minutes-long mastering job (Android 15's
  `mediaProcessing` FGS budget), progress reporting from the engine's
  `progression:` lines, and cancellation.
- VOL feature parity decisions (balance correction, MP4-always output,
  settings persistence, 13 UI languages) — product work, deliberately
  absent from the trial.
- If phone load must come down: revisit the fixed iteration counts
  (max_iter1/max_iter2) and per-band work — not the eval count
  (measured: −5 % only).

### Intended app split (user's design note, 2026-12-22)

In the user's Android concept, **CUT and VOL stay separate apps**,
exactly as on Windows:

- **CUT-type app** = cutting, with its volume adjustment. It does
  **not** carry the mastering engine.
- **VOL-type app** = volume adjustment + mastering. **Mastering is
  VOL-exclusive**, because putting the engine into CUT would make CUT
  too heavy.

This proof is therefore scoped to a VOL-type Android app only. The CUT
Android trial that already exists (cutting + volume, no engine) already
matches the CUT side of the split; nothing about the engine's weight or
speed affects it. (Windows CUT keeps its mastering mode — this note is
Android-only.)

## Bottom line

- **The engine ports to Android arm64 and its output is numerically
  equivalent to the IPP build** (corr 1.00000000, ≤1 LSB max diff at
  production settings). The port is small: 3 new source files, 1
  vendored header, 6 small edits.
- **Speed is the real cost**: PocketFFT ≈ 5.5× slower than IPP on
  x86-64; expect a several-minutes job for a 45 s song at production
  settings on a phone, and eval-count lightening does not fix that
  (fixed stages dominate; −5 %).
- **The cache must be regenerated** for any LP64 platform; the
  regenerated cache is a smaller model than production (documented
  caveat).
- Deliverables: this report; the ported tree (`work/phaselimiter/`);
  build scripts (`build-android-deps.sh`, `run_mastering*.sh`,
  `analyze.py`); all run logs (`logs/`) and outputs (`results/`); and
  the trial APK (`~/workspace/practice-audio/android-vol/`).
  Nothing published, nothing pushed, no device touched.

## Real-device test #1 and fixes (2026-12-23)

The user installed the trial APK on his Galaxy phone and ran mastering
on a 340,519,25-byte MP4. The app UI worked (file pick, mode select),
the engine started (PocketFFT backend, TBB threads in the log), then
died immediately:

```
exception (std::exception): boost::filesystem::create_directories:
Read-only file system [system:30]: "/tmp/phase_limiter", "/tmp"
quick exiting: 1
```

### Root cause

The engine's temp directory is the gflags option `--tmp`
(`src/phase_limiter/main.cpp:132`, non-MSVC default
`"/tmp/phase_limiter"`), consumed at `main.cpp:525` (and 279) by
`bakuage::TemporaryFiles`, whose constructor (`deps/bakuage/src/
file_utils.cpp`) calls `boost::filesystem::create_directories`.
Android has no writable `/tmp`, so this throws before any processing.
The port and the qemu runs never hit it because the host has a `/tmp`.

### Fix (app-side, engine untouched)

`Core.mastering()` in the trial app now passes
`--tmp <cacheDir>/work/phase_limiter` explicitly — the app's private
cache area, the same directory the app already passes as TMPDIR.
No engine change was needed: the option already existed; the app
simply never set it. Other absolute-path consumers were audited:

- `boost::filesystem::temp_directory_path()` (HNSW temp files in
  `deps/bakuage/include/bakuage/hnsw_serialization.h`, used by the
  sound-quality model load) honours TMPDIR on POSIX; the app already
  sets TMPDIR=<cacheDir>/work for the engine process. Covered.
- `--sound_quality2_cache`: already an absolute path in filesDir.
- Output staging (`PublishFile`): sibling of the destination (work
  dir). Fine. No other `/tmp` or absolute POSIX paths exist in the
  engine's mastering path (CImg's `/tmp` probe is tools-only and not
  linked into the engine).

### Also added in the same rebuild: mastering pre-balance switch

At the user's request (same switch as decided for Windows VOL/CUT;
his preference is ON), the trial UI gained a checkbox
「左右を合わせてからマスタリング」, default ON, mastering mode only
(greyed out in level mode). The trial app persists no settings, so
the switch is session-only and returns to ON at each launch.

When ON, the app decodes the input itself to a float WAV
(2ch/44100/pcm_f32le — the exact format the engine's internal decode
produces), measures per-channel RMS in Java with the Windows VOL
method (100 ms blocks; combined block RMS > −50 dBFS gate; RMS over
active blocks — `Program.Measure` in the Windows app), computes the
geometric-mean gains of Windows `Level.Balance`
(`balL = √(rmsL·rmsR)/rmsL`, `balR = √(rmsL·rmsR)/rmsR`, no
correction if a channel is silent), applies them with ffmpeg's
`pan` filter, and feeds the corrected WAV to the engine with
`--disable_input_encode true`. When OFF, the extracted WAV is fed
unchanged. Deviation from Windows, by design for a trial: if no
active block is measured, the correction is skipped with a log line
instead of failing the run. The bundled ffmpeg was verified to
include everything this path needs (wav demuxer/muxer, pcm_f32le
decoder/encoder, pan/loudnorm/volume filters). Side benefit: the
engine no longer needs to decode non-WAV inputs itself in the app
flow. Level mode is unchanged.

### Verification (this environment; no Android device/emulator here)

- A/B control under qemu-aarch64 with the APK's extracted engine:
  `--tmp /proc/phase_limiter` reproduces the same create_directories
  exception naming the given path → the flag governs the location.
  With `--tmp` in a scratch "work" dir, the directory is created
  there and the pipeline runs.
- Full mastering completions under qemu (exit 0, output WAV
  produced, temp files cleaned) with `--tmp` set — using a WAV
  input and a qemu-forwarding wrapper for the engine's ffmpeg
  calls. Two substitutions were forced by qemu-user's limits and
  are NOT properties of the fix: (1) guest→guest execve of another
  aarch64 ELF fails under qemu-user (ENOEXEC), so the engine's
  ffmpeg was a static arm build reached through a host-shell
  wrapper; (2) that static build is WAV-only, so an MP4-input qemu
  run cannot complete here — the APK's own ffmpeg is an Android
  PIE (interpreter /system/bin/linker64) that only a real device
  can exec. The engine→ffmpeg exec on-device therefore remains
  device-only verification, as does a full-length song at
  production settings (40000 evals).
- The new Java code was exercised end-to-end on the host JVM
  (Core.java is Android-free): a synthetic WAV with L −9.03 dB /
  R −27.09 dB RMS measured exactly, gains ×0.3536 / ×2.8284
  computed, the pan-corrected WAV measured back at exactly
  0.125000 / 0.125000 (the geometric mean), and the engine started
  on it; with the switch OFF, no balance step ran and the engine
  started on the plain extracted WAV.
- Rebuilt APK: `~/workspace/practice-audio/android-vol/
  REMUJP_VOL-android-trial.apk`, sha256
  8cc85f3de3ba6bbd361e699b37476a1c93d508b6b9a612f516f9945cdf1a35ef,
  same debug keystore (installs over the previous trial), native
  libs byte-identical to the previous build; classes.dex verified
  to contain both the `--tmp` argument and the balance code.

Next device run should confirm: mastering a real MP4 end-to-end
(engine's ffmpeg decode is now done by the app; the engine still
execs the bundled ffmpeg itself for its final encode), and the
balance switch's audible result.

## 2026-12-23 (later): real-device run confirmed + launcher icon

- **Real-device mastering confirmed working.** The user installed
  the rebuilt trial (with the `--tmp` fix and the balance switch)
  on his Galaxy phone and ran mastering on-device on the morning
  of 2026-12-23: it completed. This closes the device-only item
  left open above (full MP4 mastering end-to-end, including the
  engine's own final-encode ffmpeg exec).
- **Launcher icon replaced.** The previous icon was a one-off
  redraw whose "VOL" lettering collapsed at launcher size (the
  user: two unreadable glyphs). Of three candidates prepared in
  `~/workspace/practice-audio/android-vol/icon-candidates/`, the
  user chose **candidate 2 ("VOL clear")** — large, clearly
  readable VOL matching the Windows icon. The APK now ships a
  proper adaptive icon: `res/mipmap-anydpi-v26/ic_launcher.xml`
  with background `@color/ic_launcher_background` (#050508, the
  master's measured flat ground) and per-density
  `ic_launcher_foreground.png` (432-master artwork with the
  ground knocked out, drawn at 2/3 of the 108dp canvas, i.e.
  inside the safe zone), plus per-density legacy
  `ic_launcher.png` from the same master. The old one-off
  `mipmap-xxxhdpi/ic_launcher.png` was replaced by the generated
  density set. Verified from the packaged APK: adaptive-icon XML
  and all density assets present, and the xxxhdpi foreground
  composited over the background reproduces candidate 2 exactly.
- Rebuilt APK: `~/workspace/practice-audio/android-vol/
  REMUJP_VOL-android-trial.apk`, sha256
  1d63e51c10b9c5dc38e18e7c9cb24297554dd5c3e9668ca8b635c3c4ebe44dc9,
  same debug keystore (installs over the previous trial).
