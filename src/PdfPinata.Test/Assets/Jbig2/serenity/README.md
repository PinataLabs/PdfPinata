# JBIG2 test files from SerenityOS

The `.jbig2` files in this folder are from the SerenityOS repository,
<https://github.com/SerenityOS/serenity>, folder `Tests/LibGfx/test-inputs/jbig2`, at commit
`25021aac6a9cdb59e1cbbeec6bcce97abec63908`. They are unchanged. Two files of that folder are left
out for their size, `bitmap-symbol-manysyms.jbig2` and
`bitmap-symbol-symhuff-texthuff-manysyms.jbig2`, and `annex-h.jbig2` is one folder up.

Each file codes the same 399 by 400 bitmap with a different part of ITU-T T.88. The name says
which. `bitmap.pbm` is that bitmap. It is `Tests/LibGfx/test-inputs/bmp/bitmap.bmp` of the same
repository, converted with `magick bitmap.bmp -threshold 50% bitmap.pbm`.

`Jbig2CorpusTests` decodes every file and compares the result with `bitmap.pbm`.

## Licence

SerenityOS is under the BSD 2-Clause License. The files here are redistributed under it.

```
BSD 2-Clause License

Copyright (c) 2018-2026, the SerenityOS developers.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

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
