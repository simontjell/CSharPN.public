# Changelog

## [1.0.0](https://github.com/simontjell/CSharPN.public/compare/v0.4.0...v1.0.0) (2026-12-12)


### ⚠ BREAKING CHANGES

* **core:** a page whose arcs go against the type of a port is rejected.
* Input/Output on timed places throw; lambdas passed to Input, TimedOutput and Delay must be expression trees (or use the overloads taking a delegate and a label); StopOnDeadlock is removed; duplicate names and a second Guard throw.

### Features

* **analysis:** state space analysis, xUnit integration, and a state space view in the visualizer ([#25](https://github.com/simontjell/CSharPN.public/issues/25)) ([2b40acb](https://github.com/simontjell/CSharPN.public/commit/2b40acbb2994a39fac90d046071f9eee422ca373))
* **core:** enforce port types; canonical multiset printing; dead code and docs cleanup ([#39](https://github.com/simontjell/CSharPN.public/issues/39)) ([c7156ee](https://github.com/simontjell/CSharPN.public/commit/c7156eefa2c1cda363e27a16d4895b32ec5fd4b9))
* **visualizer:** choose among a file's models; keep the state graph unfolded on reload ([#42](https://github.com/simontjell/CSharPN.public/issues/42)) ([847a232](https://github.com/simontjell/CSharPN.public/commit/847a23286376b03a3da99c775839a2ca2d964ebf))


### Bug Fixes

* **visualizer:** one model instance per tab; catalog models keep resource identity ([#38](https://github.com/simontjell/CSharPN.public/issues/38)) ([7acf7c3](https://github.com/simontjell/CSharPN.public/commit/7acf7c30cbcc396695e596ab921829f6f853ec43)), closes [#30](https://github.com/simontjell/CSharPN.public/issues/30) [#32](https://github.com/simontjell/CSharPN.public/issues/32)


### Code Refactoring

* one enabling and occurrence rule; colours-only arcs on timed places ([#37](https://github.com/simontjell/CSharPN.public/issues/37)) ([c98506f](https://github.com/simontjell/CSharPN.public/commit/c98506f1372008ecb0d49f50694717c116b1748d))

## [0.4.0](https://github.com/simontjell/CSharPN.public/compare/v0.3.1...v0.4.0) (2026-11-06)


### Features

* build PNSE'26 paper to PDF and publish to CSharPN.public ([#23](https://github.com/simontjell/CSharPN.public/issues/23)) ([9ae9493](https://github.com/simontjell/CSharPN.public/commit/9ae94933685d6be0cf155454d5eb020910abb984))
* show multisets in CPN ML notation, with line breaks in marking boxes ([#27](https://github.com/simontjell/CSharPN.public/issues/27)) ([6f91be8](https://github.com/simontjell/CSharPN.public/commit/6f91be8ba3c9d02d70cdc3cc4ee08dee263f1fa8))
* variables are named after their C# symbols; visualizer polish ([#26](https://github.com/simontjell/CSharPN.public/issues/26)) ([1260c5e](https://github.com/simontjell/CSharPN.public/commit/1260c5e3e5c64664a5dc6e0e614ee356f09d6bf0))

## [0.3.1](https://github.com/simontjell/CSharPN.public/compare/v0.3.0...v0.3.1) (2026-09-02)


### Continuous Integration

* attach the VS Code extension VSIX to every release ([#21](https://github.com/simontjell/CSharPN.public/issues/21)) ([e8b55d3](https://github.com/simontjell/CSharPN.public/commit/e8b55d31fd409a48520af0c8b5a93d1eca3126f5))

## [0.3.0](https://github.com/simontjell/CSharPN.public/compare/v0.2.1...v0.3.0) (2026-09-02)


### Features

* automatic layout with the full Sugiyama framework tuned for Petri nets ([#19](https://github.com/simontjell/CSharPN.public/issues/19)) ([81c4900](https://github.com/simontjell/CSharPN.public/commit/81c4900e434fcf2dbfc27817988bd7f1400b12b5))
* bind variables across arcs per Jensen & Kristensen / CPN Tools semantics ([#16](https://github.com/simontjell/CSharPN.public/issues/16)) ([e1e6f2a](https://github.com/simontjell/CSharPN.public/commit/e1e6f2ab5d502ab6cf1ba4b57f219efee1d9acf6))
* **examples:** Match transition in Simple binds one variable on two input arcs ([#18](https://github.com/simontjell/CSharPN.public/issues/18)) ([1b203e7](https://github.com/simontjell/CSharPN.public/commit/1b203e790e8357c637b30a87bc522419803d33b8))
* guards are expressions over the transition's variables, checked when built ([#20](https://github.com/simontjell/CSharPN.public/issues/20)) ([f991aa6](https://github.com/simontjell/CSharPN.public/commit/f991aa616b89ab622bc20c5c4ba586d30c8768d6))

## [0.2.1](https://github.com/simontjell/CSharPN.public/compare/v0.2.0...v0.2.1) (2026-06-27)


### Bug Fixes

* support multi-file models ([2e51496](https://github.com/simontjell/CSharPN.public/commit/2e51496e61dc2ce448ca5bc6ec44b9611bb2728f))

## [0.2.0](https://github.com/simontjell/CSharPN.public/compare/v0.1.0...v0.2.0) (2026-06-26)


### Features

* publish CSharPN.Core to GitHub Packages, semver via release-please ([#14](https://github.com/simontjell/CSharPN.public/issues/14)) ([4f1373f](https://github.com/simontjell/CSharPN.public/commit/4f1373fd1cf3ed95dbaa550d4caee469471d5784))
