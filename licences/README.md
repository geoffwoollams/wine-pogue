# Licences of the third-party components

Every runner copies these files into its `licenses/` folder (scripts/make-runner.sh), with wine-pogue's own NOTICE,
LGPL 3 and GPL 3 texts.

- Wine and what it bundles in its own libs/ (built into its DLLs): wine.txt, and capstone, compiler-rt, faudio,
  ffmpeg-in-wine, fluidsynth-in-wine, gsm, icu, jxrlib, lcms2, libc++, libc++abi, libjpeg, libpng, libtiff, libunwind,
  libxml2, libxslt, mpg123, musl, openldap, sqlite, symcrypt, vkd3d, zlib
- D3D10/11: dxvk.txt. D3D12 and GE-Proton's WinRT DLLs: vkd3d-proton.txt, ge-proton.txt
- Audio and video decoding (winedmo.so): ffmpeg.txt, dav1d.txt
- Web views: quickjs.txt (uwpweb.so), babel, core-js, whatwg-fetch, abortcontroller-polyfill; wine-gecko.txt
- ARM apps (wowarmhw.dll): dynarmic, xbyak, mcl, fmt, robin-map, boost; on ARM64 hosts also oaknut and llvm.txt (the
  libc++, libc++abi, libunwind and compiler-rt built into it by llvm-mingw)
- ARM64 hosts (the ARM64 runner, scripts/build-wine-arm64.sh, not yet released): fex.txt (FEX, from GE-Proton's ARM64
  build: x86 and x64 programs)
- DOS games (downloaded by players, not in the runners; its archive carries its own LICENSES/): dosbox-x.txt,
  fluidsynth.txt, generaluser-gs.txt
