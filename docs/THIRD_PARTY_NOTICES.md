# Third-party notices

The native library `lyrascale_native` shipped in the `Lyrascale` package
(`runtimes/<rid>/native/`) is compiled from Go source that links `tailscale.com` (BSD-3-Clause)
and its dependencies. The full license text of every Go module linked into the native binaries
is included in that package under `licenses/`, generated with `go-licenses save` for each of the
four platforms when the package is built. The `Lyrascale.AspNetCore` package contains no native
code.

The in-process test control server in the Go source (built only for tests, not part of the
library in this package) is adapted from libtailscale
(https://github.com/tailscale/libtailscale), distributed under the following license:

```
BSD 3-Clause License

Copyright (c) 2023 Tailscale & AUTHORS.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its
   contributors may be used to endorse or promote products derived from
   this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

The icon (`assets/icon.png`, packed as `icon.png`) is "lyra" by Ahmad Arzaha from Noun Project
(https://thenounproject.com/icon/lyra-3977270/), licensed under CC BY 3.0
(https://creativecommons.org/licenses/by/3.0/). It was cropped, resized and placed on a white
rounded background.

"Tailscale" is a registered trademark of Tailscale Inc. This project is not affiliated with
or endorsed by Tailscale Inc.