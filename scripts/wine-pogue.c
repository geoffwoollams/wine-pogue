/* bin/wine-pogue: which release this folder is, and the newest one in its place, only when asked. LGPL-3.0-or-later.
 * scripts/make-runner.sh compiles it, and scripts/package-release.sh writes the list of files */
#include "pogue_update.h"

#include <stdio.h>
#include <string.h>

#ifdef __aarch64__
#define SUMS "wine-pogue-aarch64.tar.xz.sha256"
#else
#define SUMS "wine-pogue-x86_64.tar.xz.sha256"
#endif

int main(int argc, char **argv)
{
    if (argc == 2 && !strcmp(argv[1], "version")) return puts(WINE_POGUE_VERSION) < 0;
    if (argc == 2 && !strcmp(argv[1], "update"))
        return pogue_update(&(PogueUpdate){.name = "wine-pogue", .version = WINE_POGUE_VERSION, .program = "bin/wine-pogue",
            .sums = SUMS, .list = "share/wine/uwp/files"});
    fputs("usage: wine-pogue version\n"
          "       wine-pogue update     gets the newest release and puts it in this one's place\n"
          "Programs are started with wine, which is beside this.\n", stderr);
    return 2;
}
