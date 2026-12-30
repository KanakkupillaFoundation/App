# Bundled fonts

The nine fonts in `src/Kanakkupilla.UI/Assets/Fonts` retain their original bytes.
Their embedded copyright and license declarations are reproduced in
`Assets/Fonts/Licenses/NOTICE.txt`, with the complete official
[SIL OFL 1.1](https://openfontlicense.org/open-font-license-official-text/) and
[Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0.txt) texts beside it.

The UI resource inclusion packages these texts with the font assets. Platform hosts also include
readable `font-licenses` files as Android assets, iOS/macOS bundle resources, and desktop
output/publish content. Package inspection at the final gate must confirm their actual locations.
NuGet-supplied Inter and other dependencies retain their separate package/license notices.

Font changes must retain source/provenance, copyright and distribution notices and must be
reviewed against the applicable license. Binary metadata inspection establishes identity and
declared terms; native shaping, fallback glyphs and accessibility acceptance require runtime
verification. The unused root-level diagnostic font is not added to a host's packaged assets.
