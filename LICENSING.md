# JVT licensing

Copyright © 2019–2026 Jani Luostarinen (Janicxz) and contributors.

JVT's original application code, including the original JVTCap source, is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, **either version 3 of the License, or (at your option) any later version**. SPDX: `GPL-3.0-or-later`. The [full license](LICENSE) includes the warranty and liability terms.

This grant covers original JVT source, including original build, installer and test code. It does not change the license of third-party components, transfer trademark rights, grant codec patent rights, or relicense footage, screenshots, logos or other material belonging to other rightsholders. Website/demo media is not part of the Windows app or required to build it and is not included in this grant. See [Third-party notices](packaging/THIRD-PARTY-NOTICES.md) and the [dependency review](research/LICENSE-AUDIT.md).

## Source for a Windows download

Each new GPL release includes **JVT-Source.zip** next to the installer and portable ZIP on the same release page, without extra charge. It contains the exact JVT source and release/build/install scripts. It includes the source of the shipped LGPL FlyleafLib library, which retains its upstream license. The other dependency source links are in the third-party notices. The SHA-256 manifest covers the source and both binaries. The binary packages include **JVT-SOURCE.txt** with the corresponding commit, SDK version and source links. See [Development](DEVELOPMENT.md) and [installer build instructions](packaging/installer/README.md).

JVT does not bundle native FFmpeg. Compatible native playback DLLs and standalone encoder tools obtained separately keep their own terms. See the [FFmpeg catalog](research/DEPENDENCY-CATALOG.md).
