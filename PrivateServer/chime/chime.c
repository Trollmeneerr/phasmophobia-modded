/* Replacement for the old KS_Diagnostics_Process.dll stand-in, for modded mode only.
 * Like the old one, every function does nothing and returns 0. Instead of two loud beeps it plays one soft
 * chime when the game loads it. Change the notes or VOLUME below, then run build.cmd. */
#include <windows.h>
#include <mmsystem.h>
#include <math.h>
#include <string.h>

#define RATE 44100
#define SECONDS 2.6
#define VOLUME 0.07 /* 0 = silent, 1 = as loud as possible */
#define SAMPLES ((int)(RATE * SECONDS))

static const struct { double start, pitch, level; } Notes[] = {
    { 0.00, 261.63, 0.6 }, /* C4, G4, C5, E5: a slow, warm C major */
    { 0.16, 392.00, 0.7 },
    { 0.32, 523.25, 0.8 },
    { 0.52, 659.26, 0.7 },
};

#pragma pack(push, 1)
static struct {
    char riff[4]; DWORD size; char wave[4], fmt[4]; DWORD fmtSize; WORD format, channels; DWORD rate, bytes; WORD align, bits;
    char data[4]; DWORD dataSize; short sound[SAMPLES];
} Wav;
#pragma pack(pop)

__declspec(dllexport) void *Nothing(void) { return 0; }

void Render(void)
{
    memcpy(Wav.riff, "RIFF", 4); memcpy(Wav.wave, "WAVE", 4); memcpy(Wav.fmt, "fmt ", 4); memcpy(Wav.data, "data", 4);
    Wav.size = sizeof Wav - 8; Wav.fmtSize = 16; Wav.format = 1; Wav.channels = 1; Wav.rate = RATE;
    Wav.bytes = RATE * 2; Wav.align = 2; Wav.bits = 16; Wav.dataSize = sizeof Wav.sound;

    for (int i = 0; i < SAMPLES; i++) {
        double now = (double)i / RATE, sum = 0;
        for (int n = 0; n < (int)(sizeof Notes / sizeof *Notes); n++) {
            double t = now - Notes[n].start, w = 2 * 3.14159265358979 * Notes[n].pitch * t;
            if (t < 0) continue;
            double attack = t < 0.015 ? t / 0.015 : 1; /* no click at the start */
            /* music box: a pure tone that rings out, plus a faint overtone that fades quickly */
            sum += Notes[n].level * attack * (sin(w) * exp(-2.6 * t) + 0.12 * sin(3 * w) * exp(-9 * t));
        }
        double left = SECONDS - now, fade = left < 0.3 ? left / 0.3 : 1;
        Wav.sound[i] = (short)(32767 * VOLUME * fade * sum / 2);
    }
}

static DWORD WINAPI Play(LPVOID unused)
{
    Render();
    PlaySoundA((LPCSTR)&Wav, NULL, SND_MEMORY | SND_SYNC | SND_NODEFAULT);
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE self, DWORD reason, LPVOID reserved)
{
    if (reason == DLL_PROCESS_ATTACH) {
        HMODULE pinned; /* stay loaded while the chime plays */
        GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, (LPCSTR)&Wav, &pinned);
        DisableThreadLibraryCalls(self);
        HANDLE thread = CreateThread(NULL, 0, Play, NULL, 0, NULL); /* the game doesn't have to wait for the sound */
        if (thread) CloseHandle(thread);
    }
    return TRUE;
}
