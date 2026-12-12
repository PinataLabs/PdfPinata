# Third-party notices

This package contains one file that is not PdfPinata's own.

## FOGRA39L_coated.icc

An ICC profile of the FOGRA39L characterisation data, for offset printing on coated paper
(ISO 12647-2:2004). It is embedded in the assembly unchanged and is what `IccColorManagement`
draws DeviceCMYK through where a document names no CMYK output intent.

- Source: CTAN, `support/colorprofiles`, version 20181105
  (<https://ctan.org/pkg/colorprofiles>).
- Size: 121368 bytes.
- SHA-256: `b35713ef7eff09349d4c3249e5f377736d06d8a2671c54712971a3546bf17c57`.

The package's README says where the file came from:

> The .icc files were generated from the .xml files using cd-create-profile from the colord
> package by Peter Selinger.
>
> The ICC files were generated from the XML files by me, today, using the open-source program
> /usr/bin/cd-create-profile, which is also part of the Debian colord-1.4.3 package.
>
> Since the ICC files just contain the information from the XML files in a different data format,
> the ICC files are not in themselves original works and therefore not copyrightable in their own
> right. However, for greater clarity, to the extent that I have any rights to these files as
> their creator, I hereby waive all of my rights to the work worldwide under copyright law,
> including all related and neighboring rights, to the extent allowed by law.
>
> Each ICC files also contains a UTF-16 encoding of the statement "This profile is free of known
> copyright restrictions".

And it gives the licence of the data the profile was made from:

```
FOGRA39L_coated
Copyright:  Kai-Uwe Behrmann <www.behrmann.name>
            Marti Maria <www.littlecms.com>
            Photogamut <www.photogamut.org>
            Graeme Gill <www.argyllcms.com>
            ColorSolutions <www.basICColor.com>

The zlib/libpng License

This software is provided 'as-is', without any express or implied
warranty. In no event will the authors be held liable for any damages
arising from the use of this software.

Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:

  1. The origin of this software must not be misrepresented; you must not
  claim that you wrote the original software. If you use this software
  in a product, an acknowledgment in the product documentation would be
  appreciated but is not required.

  2. Altered source versions must be plainly marked as such, and must not be
  misrepresented as being the original software.

  3. This notice may not be removed or altered from any source
  distribution.

NO WARRANTY

  BECAUSE THE DATA IS LICENSED FREE OF CHARGE, THERE IS NO WARRANTY
FOR THE DATA, TO THE EXTENT PERMITTED BY APPLICABLE LAW.  EXCEPT WHEN
OTHERWISE STATED IN WRITING THE COPYRIGHT HOLDERS AND/OR OTHER PARTIES
PROVIDE THE DATA "AS IS" WITHOUT WARRANTY OF ANY KIND, EITHER EXPRESSED
OR IMPLIED, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE.  THE ENTIRE RISK AS
TO THE QUALITY AND PERFORMANCE OF THE DATA IS WITH YOU.  SHOULD THE
DATA PROVE DEFECTIVE, YOU ASSUME THE COST OF ALL NECESSARY SERVICING,
REPAIR OR CORRECTION.

 IN NO EVENT UNLESS REQUIRED BY APPLICABLE LAW OR AGREED TO IN WRITING
WILL ANY COPYRIGHT HOLDER, OR ANY OTHER PARTY WHO MAY MODIFY AND/OR
REDISTRIBUTE THE DATA AS PERMITTED ABOVE, BE LIABLE TO YOU FOR DAMAGES,
INCLUDING ANY GENERAL, SPECIAL, INCIDENTAL OR CONSEQUENTIAL DAMAGES ARISING
OUT OF THE USE OR INABILITY TO USE THE DATA (INCLUDING BUT NOT LIMITED
TO LOSS OF DATA OR DATA BEING RENDERED INACCURATE OR LOSSES SUSTAINED BY
YOU OR THIRD PARTIES OR A FAILURE OF THE DATA TO OPERATE WITH ANY OTHER
PROGRAMS), EVEN IF SUCH HOLDER OR OTHER PARTY HAS BEEN ADVISED OF THE
POSSIBILITY OF SUCH DAMAGES.
```
