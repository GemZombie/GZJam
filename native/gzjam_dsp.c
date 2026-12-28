/*
 * GZJam's own sound processing, in C (#344). BASS calls these on its audio thread, many times a
 * second. They were .NET code, and whenever .NET stopped GZJam to tidy its memory (a garbage
 * collection), the audio thread had to wait for it too: at Hot Jam on 2026-11-09 the room heard
 * gaps (#343). Code here runs no .NET, so nothing GZJam does can hold up the sound.
 *
 * The app owns the state each one works on (allocated by GZJam.Audio, laid out as in
 * NativeDsp.cs) and passes it as BASS's "user" pointer. The audio thread raises meter peaks and
 * flags; the window's thread takes them (exchanging them for 0) and sets the volume and mono.
 *
 * Built by native/build.sh (macOS, Linux) and native/build.cmd (Windows), and by the Native
 * workflow on GitHub; the libraries are kept in lib/bass/<platform> beside BASS's own.
 *
 * MIT License, as the rest of GZJam.
 */
#ifdef _MSC_VER
/* No headers and no C runtime on Windows: it builds with the compiler alone, needs nothing
   installed beside it, and has no runtime to start (linked with /NOENTRY /NODEFAULTLIB). */
typedef int int32_t;
typedef unsigned int uint32_t;
typedef unsigned long long uint64_t;
typedef long long int64_t;
typedef unsigned short uint16_t;
long _InterlockedCompareExchange(long volatile *destination, long exchange, long comparand);
#pragma intrinsic(_InterlockedCompareExchange)
int _fltused = 0;   /* floating point without the runtime */
#else
#include <stdint.h>
#endif

#ifdef _WIN32
#define EXPORT __declspec(dllexport)
#define CALLBACK __stdcall
#else
#define EXPORT __attribute__((visibility("default")))
#define CALLBACK
#endif

/* Bumped whenever a layout below changes, so the app can tell an old library from a new one.
   2: a deck's fade-out (gz_fade), started by the app or at a point in the song (#359).
   3: an output's mixing thread joins Windows' pro audio class, and its longest wait (#381).
   4: a microphone or line input, on its own short way to the speakers (#121). */
#define GZ_VERSION 4

typedef union { float f; int32_t i; } bits;

static int32_t compare_exchange(volatile int32_t *at, int32_t value, int32_t expected)
{
#ifdef _MSC_VER
    return _InterlockedCompareExchange((volatile long *)at, value, expected);
#else
    return __sync_val_compare_and_swap(at, expected, value);
#endif
}

/* Raises a peak the window's thread takes (and sets back to 0) now and then. */
static void raise_peak(volatile float *peak, float value)
{
    for (;;)
    {
        bits current, wanted;
        current.f = *peak;
        if (value <= current.f)
            return;
        wanted.f = value;
        if (compare_exchange((volatile int32_t *)peak, wanted.i, current.i) == current.i)
            return;
    }
}

static float magnitude(float x) { return x < 0 ? -x : x; }

/*
 * An output's last stage: its volume, mono fold-down, a safety limiter and its meter. Stereo
 * float samples.
 */
typedef struct
{
    volatile float volume;      /* 0 to 1; set by the app */
    volatile int32_t mono;      /* both sides the same; set by the app */
    float ceiling;              /* the limiter's ceiling, just under full scale */
    float noticeable;           /* gain below this lights the limiting light */
    float release;              /* how much of the gain reduction is left after each sample */
    float gain;                 /* the limiter's gain: the audio thread's alone */
    volatile float peak_left;   /* the loudest since the app last took them */
    volatile float peak_right;
    volatile int32_t limited;   /* the limiter turned things down noticeably since then */

    /* Windows (#381): BASS mixes for its outputs on a thread of its own, at the top of the
       ordinary priorities, where a computer busy enough can keep it waiting for longer than an
       output holds. Windows' class for pro audio (MMCSS) schedules it ahead of all that, as
       Windows' own audio is. The thread joins on its first block: Windows' functions, passed in
       by the app (null elsewhere), so this library still links to nothing. */
    void *(CALLBACK *join_class)(const uint16_t *task, uint32_t *index);   /* AvSetMmThreadCharacteristicsW */
    int32_t (CALLBACK *thread_priority)(void *thread);                    /* GetThreadPriority */
    const uint16_t *task;       /* L"Pro Audio" */
    uint32_t task_index;
    volatile int32_t joined;    /* 0 not yet, 1 joined, -1 Windows said no */

    /* The longest wait between two blocks of mixing since the app last took it, in the clock's
       ticks: what an output's buffer has to cover. */
    int32_t (CALLBACK *clock)(int64_t *now);                              /* QueryPerformanceCounter */
    int64_t last;
    volatile int64_t longest_wait;
} gz_bus;

#define THREAD_PRIORITY_TIME_CRITICAL 15

/* On the mixing thread: joins the pro audio class, once. Only BASS's own mixing thread, which
   it runs at time-critical priority: not the app's, which BASS fills a starting output on. */
static void join_class(gz_bus *bus)
{
    uint32_t index = 0;
    if (bus->joined != 0 || bus->join_class == 0 || bus->thread_priority == 0)
        return;
    if (bus->thread_priority((void *)(int64_t)-2 /* GetCurrentThread() */) != THREAD_PRIORITY_TIME_CRITICAL)
        return;
    bus->joined = bus->join_class(bus->task, &index) != 0 ? 1 : -1;
    bus->task_index = index;
}

static void time_block(gz_bus *bus)
{
    int64_t now = 0;
    if (bus->clock == 0 || !bus->clock(&now))
        return;
    if (bus->last != 0 && now - bus->last > bus->longest_wait)
        bus->longest_wait = now - bus->last;
    bus->last = now;
}

EXPORT void CALLBACK gz_bus_dsp(uint32_t handle, uint32_t channel, void *buffer, uint32_t length, void *user)
{
    gz_bus *bus = (gz_bus *)user;
    float *samples = (float *)buffer;
    uint32_t count = length / sizeof(float);
    float volume = bus->volume, gain = bus->gain, release = bus->release, ceiling = bus->ceiling;
    float left = 0, right = 0;
    int mono = bus->mono != 0, limited = 0;
    (void)handle;
    (void)channel;
    join_class(bus);
    time_block(bus);
    for (uint32_t i = 0; i + 1 < count; i += 2)
    {
        float l = samples[i] * volume, r = samples[i + 1] * volume;
        if (mono)
            l = r = (l + r) / 2;

        /* Instant attack, smooth release: the gain drops at once to keep this frame under the
           ceiling, then recovers gradually so there's no pumping. */
        gain = 1 - (1 - gain) * release;
        float peak = magnitude(l) > magnitude(r) ? magnitude(l) : magnitude(r);
        if (peak * gain > ceiling)
        {
            gain = ceiling / peak;
            if (gain < bus->noticeable)
                limited = 1;
        }
        l *= gain;
        r *= gain;

        samples[i] = l;
        samples[i + 1] = r;
        if (magnitude(l) > left)
            left = magnitude(l);
        if (magnitude(r) > right)
            right = magnitude(r);
    }
    bus->gain = gain;
    if (limited)
        bus->limited = 1;
    raise_peak(&bus->peak_left, left);
    raise_peak(&bus->peak_right, right);
}

/* A deck's meter: the loudest sample, either side, since the app last took it. */
typedef struct
{
    volatile float peak;
} gz_meter;

EXPORT void CALLBACK gz_meter_dsp(uint32_t handle, uint32_t channel, void *buffer, uint32_t length, void *user)
{
    const float *samples = (const float *)buffer;
    uint32_t count = length / sizeof(float);
    float peak = 0;
    (void)handle;
    (void)channel;
    for (uint32_t i = 0; i < count; i++)
        if (magnitude(samples[i]) > peak)
            peak = magnitude(samples[i]);
    raise_peak(&((gz_meter *)user)->peak, peak);
}

/* BASS_ChannelSetPosition, passed in by the app: this library doesn't link to BASS. */
typedef int (CALLBACK *set_position)(uint32_t handle, uint64_t position, uint32_t mode);

/*
 * A deck's jump (the JUMP key): when the song reaches a point, it carries on from another.
 * Called as the audio is mixed, so the move is seamless; the app sees "jumped" and tidies up.
 */
typedef struct
{
    set_position set_position;
    uint64_t to;                /* bytes */
    volatile int32_t jumped;
} gz_jump;

EXPORT void CALLBACK gz_jump_sync(uint32_t handle, uint32_t channel, uint32_t data, void *user)
{
    gz_jump *jump = (gz_jump *)user;
    (void)handle;
    (void)data;
    if (jump->jumped)
        return;
    jump->set_position(channel, jump->to, 0 /* BASS_POS_BYTE */);
    jump->jumped = 1;
}

/* Sets *at to value, seen by the other thread after everything written before it. */
static void publish(volatile int32_t *at, int32_t value)
{
    int32_t was;
    do
        was = *at;
    while (compare_exchange(at, value, was) != was);
}

/*
 * A deck's fade-out (#359), on its own sound as it's decoded, before it's shared out between the
 * speakers, the headphones and the booth: its gain, from where it is down to silence over a
 * number of frames. The app starts one (FADE OUT), or a position sync (gz_fade_sync) does as the
 * song reaches a point: where its music ends, or auto-play's limit. It's timed by the sound
 * itself, so it carries on, and ends, however busy the app is; the app sees it's silent and
 * pauses the deck. Asked for while one is under way, the quicker of the two wins.
 */
#define GZ_FADE_START 1
#define GZ_FADE_RESET 2

typedef struct
{
    volatile int32_t command;   /* GZ_FADE_START or GZ_FADE_RESET; the audio thread takes it */
    volatile uint32_t frames;   /* the fade asked for, in frames (0: at once); written before command */
    volatile int32_t reason;    /* why, passed on to the app: written before command */
    int32_t channels;           /* set by the app before the stream plays */
    float gain;                 /* 1 = full: the audio thread's */
    volatile float step;        /* taken off the gain each frame while fading */
    volatile float shown_gain;  /* the gain, for the app */
    volatile int32_t state;     /* 0 full, 1 fading, 2 silent */
    volatile int32_t why;       /* the strongest reason given since it started fading */
} gz_fade;

/* A point in a song where a fade starts: its own length and reason, for the fade it starts. */
typedef struct
{
    gz_fade *fade;
    uint32_t frames;
    int32_t reason;
} gz_fade_at;

EXPORT void CALLBACK gz_fade_dsp(uint32_t handle, uint32_t channel, void *buffer, uint32_t length, void *user)
{
    gz_fade *fade = (gz_fade *)user;
    float *samples = (float *)buffer;
    int32_t command = fade->command;
    (void)handle;
    (void)channel;
    if (command != 0 && compare_exchange(&fade->command, 0, command) == command)
    {
        if (command == GZ_FADE_RESET)
        {
            fade->gain = 1;
            fade->step = 0;
            fade->why = 0;
            fade->state = 0;
        }
        else
        {
            uint32_t frames = fade->frames;
            float step = frames == 0 ? 1.0f : fade->gain / (float)frames;
            if (fade->state != 1 || step > fade->step)
                fade->step = step;
            if (fade->reason > fade->why)
                fade->why = fade->reason;
            if (fade->state == 0)
                fade->state = 1;
        }
    }
    if (fade->state == 0)
        return;   /* full: left alone */

    uint32_t channels = fade->channels > 0 ? (uint32_t)fade->channels : 2;
    uint32_t frames = length / sizeof(float) / channels;
    float gain = fade->gain, step = fade->step;
    for (uint32_t i = 0; i < frames; i++)
    {
        for (uint32_t c = 0; c < channels; c++)
            samples[i * channels + c] *= gain;
        gain = gain > step ? gain - step : 0;
    }
    fade->gain = gain;
    fade->shown_gain = gain;
    if (gain <= 0)
        fade->state = 2;
}

/* A position sync, mixtime: the song has reached the point; start its fade. */
EXPORT void CALLBACK gz_fade_sync(uint32_t handle, uint32_t channel, uint32_t data, void *user)
{
    gz_fade_at *at = (gz_fade_at *)user;
    (void)handle;
    (void)channel;
    (void)data;
    at->fade->frames = at->frames;
    at->fade->reason = at->reason;
    publish(&at->fade->command, GZ_FADE_START);
}

/*
 * A microphone or line input (#121). It doesn't go through the mix, which is kept ready a third of
 * a second ahead: a voice that late can't be talked over. It has its own way to each output: BASS
 * hands over what it records a few milliseconds at a time (gz_mic_record), and a stream of its own
 * on the speakers, and one on the booth, asks for it just as the output is mixed (gz_mic_stream).
 * Between them is this ring, one side (mono), written by the one and read by the others, no locks.
 */
#define GZ_MIC_RING 32768   /* frames, a power of two: over half a second at 48 kHz */

typedef struct
{
    volatile int32_t written;   /* frames ever written (it wraps round): the recording thread's */
    int32_t channels;           /* 1 or 2; set by the app before it starts */
    volatile float level;       /* its own level; set by the app */
    volatile int32_t open;      /* the MIC key: in the room, or not */
    volatile float peak;        /* the loudest since the app last took it, at its level, open or not */
    float ring[GZ_MIC_RING];
} gz_mic;

/* One output's reading of it. The numbers of frames are at the input's rate, which the stream has. */
typedef struct
{
    gz_mic *mic;
    volatile float volume;      /* the output's own volume; set by the app */
    volatile float ceiling;     /* its limiter's: what the dipped music leaves room for */
    volatile int32_t left_only; /* the output is split: the room is its left side (the headphones its right) */
    float release;              /* as gz_bus */
    float gate_step;            /* how fast it opens and closes, a frame */
    float settle;               /* how fast it follows a change of level or volume, a frame */
    int32_t rate;
    int32_t target;             /* frames kept waiting, so that a late delivery isn't heard */
    int32_t most;               /* how far target may grow */

    /* The audio thread's alone. */
    int32_t running;
    uint32_t read;              /* frames ever read, as written */
    float fraction;             /* how far on to the next */
    float speed;                /* 1, or a hair off it: the input and the output each have their own clock */
    float gate;                 /* 0 closed to 1 open */
    float edge;                 /* 0 to 1 over a few ms when the sound starts or picks up again */
    float loudness;             /* level and volume, followed smoothly */
    float gain;                 /* the limiter's */
    float last;                 /* the last sample, let die away when there are no more */
    int32_t lowest;             /* the fewest frames left waiting, in the time counted */
    int32_t counted;

    volatile float peak;        /* the loudest that went out since the app last took it */
    volatile int32_t limited;
    volatile int32_t waiting;   /* frames waiting now, for the app: how late it is */
    volatile int32_t gaps;      /* times it ran out */
} gz_mic_out;

/* *at, with everything the other thread wrote before it. */
static int32_t acquire(volatile int32_t *at)
{
    return compare_exchange(at, 0, 0);
}

/* BASS's RECORDPROC, float samples. */
EXPORT int32_t CALLBACK gz_mic_record(uint32_t handle, const void *buffer, uint32_t length, void *user)
{
    gz_mic *mic = (gz_mic *)user;
    const float *samples = (const float *)buffer;
    uint32_t channels = mic->channels == 2 ? 2 : 1;
    uint32_t frames = length / sizeof(float) / channels, at = (uint32_t)mic->written;
    float peak = 0;
    (void)handle;
    for (uint32_t i = 0; i < frames; i++)
    {
        float x = channels == 2 ? (samples[i * 2] + samples[i * 2 + 1]) / 2 : samples[i];
        mic->ring[(at + i) & (GZ_MIC_RING - 1)] = x;
        if (magnitude(x) > peak)
            peak = magnitude(x);
    }
    publish(&mic->written, (int32_t)(at + frames));
    raise_peak(&mic->peak, peak * mic->level);
    return 1;   /* carry on */
}

/* BASS's STREAMPROC: float samples, left and right, at the input's rate. */
EXPORT uint32_t CALLBACK gz_mic_stream(uint32_t handle, void *buffer, uint32_t length, void *user)
{
    gz_mic_out *out = (gz_mic_out *)user;
    gz_mic *mic = out->mic;
    volatile float *samples = (volatile float *)buffer;   /* volatile: no memset in a library without one */
    int32_t frames = (int32_t)(length / (2 * sizeof(float))), i = 0;
    uint32_t written = (uint32_t)acquire(&mic->written);
    int32_t waiting = (int32_t)(written - out->read);
    float open = mic->open ? 1.0f : 0.0f, wanted = mic->level * out->volume;
    float ceiling = out->ceiling, peak = 0;
    int left_only = out->left_only != 0, limited = 0;
    (void)handle;

    /* Starts (or starts again) once enough is waiting, from the newest: a wait is never made up
       later. The same when far more is waiting than should be, after the output was held up. */
    if (!out->running ? waiting < 0 || waiting >= frames + out->target
                      : waiting < 0 || waiting > frames + out->target + out->rate / 10)
    {
        out->read = written - (uint32_t)(frames + out->target);
        out->running = (int32_t)written < 0 || (int32_t)written >= frames + out->target;
        out->fraction = 0;
        out->speed = 1;
        out->edge = 0;
        out->lowest = GZ_MIC_RING;
        out->counted = 0;
    }

    for (; out->running && i < frames; i++)
    {
        float x, step = out->gate_step;
        if ((int32_t)(written - out->read) < 2)
        {
            /* Run out: quiet until there's enough again, and a little more kept from now on. */
            out->running = 0;
            out->gaps++;
            out->target += out->rate / 200;
            if (out->target > out->most)
                out->target = out->most;
            break;
        }
        x = mic->ring[out->read & (GZ_MIC_RING - 1)];
        x += (mic->ring[(out->read + 1) & (GZ_MIC_RING - 1)] - x) * out->fraction;
        out->fraction += out->speed;
        while (out->fraction >= 1)
        {
            out->fraction -= 1;
            out->read++;
        }

        if (out->gate < open)
            out->gate = out->gate + step < open ? out->gate + step : open;
        else if (out->gate > open)
            out->gate = out->gate - step > open ? out->gate - step : open;
        if (out->edge < 1)
            out->edge = out->edge + 0.005f < 1 ? out->edge + 0.005f : 1;
        out->loudness += (wanted - out->loudness) * out->settle;
        x *= out->gate * out->edge * out->loudness;

        /* The limiter: as gz_bus_dsp's. */
        out->gain = 1 - (1 - out->gain) * out->release;
        if (magnitude(x) * out->gain > ceiling)
        {
            out->gain = ceiling / magnitude(x);
            limited = 1;
        }
        x *= out->gain;
        out->last = x;
        if (magnitude(x) > peak)
            peak = magnitude(x);
        samples[i * 2] = x;
        samples[i * 2 + 1] = left_only ? 0 : x;
    }
    for (; i < frames; i++)
    {
        out->last = magnitude(out->last) > 0.00001f ? out->last * 0.98f : 0;
        samples[i * 2] = out->last;
        samples[i * 2 + 1] = left_only ? 0 : out->last;
    }

    if (out->running)
    {
        /* The two clocks never quite agree. Every half second: more always left waiting than
           needed, a hair faster (0.2%, too little to hear in a voice); almost none, a hair slower. */
        waiting = (int32_t)(written - out->read);
        out->waiting = waiting;
        if (waiting < out->lowest)
            out->lowest = waiting;
        out->counted += frames;
        if (out->counted >= out->rate / 2)
        {
            out->speed = out->lowest > out->target ? 1.002f : out->lowest < out->target / 4 ? 0.998f : 1.0f;
            out->lowest = GZ_MIC_RING;
            out->counted = 0;
        }
    }
    raise_peak(&out->peak, peak);
    if (limited)
        out->limited = 1;
    return length;
}

EXPORT int32_t gz_version(void)
{
    return GZ_VERSION;
}
