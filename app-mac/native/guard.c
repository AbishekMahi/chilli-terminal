// Linked into the program itself, so it runs before the .NET runtime starts. The runtime would load code named by these
// variables (startup hooks, profilers) or let another program attach to it, and the session host trusts this program file,
// so none of that may get in. Sessions get none of these variables either (MacPty.cs, BaseEnv).
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

extern char **environ;

__attribute__((constructor, used)) static void chilli_guard(void)
{
    for (int again = 1; again;)
    {
        again = 0;
        for (char **e = environ; e && *e; e++)
        {
            const char *eq = strchr(*e, '=');
            size_t n = eq ? (size_t)(eq - *e) : 0;
            char k[256];
            if (n == 0 || n >= sizeof k) continue;
            if (strncasecmp(*e, "DOTNET_", 7) && strncasecmp(*e, "CORECLR_", 8) && strncasecmp(*e, "COMPlus_", 8)
                && strncasecmp(*e, "MONO_", 5)) continue;
            memcpy(k, *e, n);
            k[n] = 0;
            // the list has changed: start again
            if (unsetenv(k) == 0) { again = 1; break; }
        }
    }
    setenv("DOTNET_EnableDiagnostics", "0", 1);
    // A small first area for new objects, 4 MB in hexadecimal: .NET would choose it by the cache of the processor, which is
    // far more than Chilli needs.
    setenv("DOTNET_GCgen0size", "400000", 1);
    // no extra copies of the code for measuring
    setenv("DOTNET_TieredPGO", "0", 1);
}

int chilli_guard_linked(void) { return 1; }
