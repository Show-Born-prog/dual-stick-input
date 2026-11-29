# 同梱ライブラリ

## Lucide USB icon

タイトルバーのUSBアイコンは Lucide 1.17.0 の USB を使用しています。[Lucide License](https://lucide.dev/license)

ISC License

Copyright (c) 2026 Lucide Icons and Contributors

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

## SDL3 3.4.16

Simple DirectMedia Layer / Sam Lantinga and contributors。zlibライセンス。
公式配布：<https://github.com/libsdl-org/SDL/releases/tag/release-3.4.16>

- 取得物：SDL3-3.4.16-win32-x64.zip
- ZIP SHA256：`4217944b4e51457af4a59c82d883f8443b3e65964b2acd8943484c492756c4b6`
- SDL3.dll SHA256：`1f98969319302a100931f4385e5918a0bd53ab07773040682d22e7edb54858c0`
- ライセンス全文はソースの `third-party/SDL3/LICENSE.txt`、配布ZIPの `SDL3-LICENSE.txt` に同梱。
- DLLは改変していません。入力経路からダウンロードは行いません。

## .NET 10

配布ZIPにはMicrosoft.NETCore.AppとMicrosoft.WindowsDesktop.Appのwin-x64ランタイムを同梱しています。使用した各ランタイムの版は `DualStickInput.runtimeconfig.json` で確認できます。
配布ZIPの `licenses/` には、使用したNuGetパッケージのライセンス・同梱の第三者表示と、Microsoftの追加の第三者表示を収録しています。
