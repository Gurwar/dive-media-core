# DIVE Media Core

Shared Unity package for DIVE media products.

This package owns reusable media primitives and provider integrations. Product repositories own their editor windows, scenes, product-specific workflows, and presentation.

Planned modules:

- MP4/AVC inspection and decoding (`Runtime/VideoDecoding`)
- Music listening-profile primitives (`Runtime/Music`)
- Cross-media generation request/result contracts (`Runtime/Generation`)
- Runway text-to-video provider client, local credential adapter, and export orchestration (`Editor/VideoGeneration`)

No secret is stored in this package. The Runway adapter continues to use the existing Windows Credential Manager entry (`VideoDecoder.VideoLab.Runway`) or `RUNWAYML_API_SECRET`, so existing VideoLab keys remain available after the extraction.
