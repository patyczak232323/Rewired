# Contributing to Rewired

Thanks for wanting to help. Rewired is a small project, so every bug report, circuit and pull request makes a real difference. Issues can be written in English or Polish.

## Ways to help

- **Report a bug.** The most useful reports come with the project attached: sequential circuits, feedback loops and big nested chips that behave wrong are exactly what the simulator needs to see. Use the [bug report form](https://github.com/patyczak232323/Rewired/issues/new?template=bug_report.yml).
- **Suggest a feature** with the [feature request form](https://github.com/patyczak232323/Rewired/issues/new?template=feature_request.yml).
- **Share a circuit.** A computer, a game or a clever chip you built can become an example project.
- **Send a pull request.** Fixes, tests, translations and documentation are all welcome.
- **Star the repository and tell people about it.** It really helps a small project get found.

## The one rule of the simulator

Rewired simulates every circuit **from NAND gates up**. A speed-up may compile, cache or batch gates, but it must give exactly the same result as the gate-level engine, and it must never replace a chip with a hand-written behavioural model. Changes to the engine need tests that compare the fast path with the gate-level one. [How the simulator works](Docs/how-it-works.md) explains the existing accelerators and how they are checked.

## Engine tests

`Tools/EngineTests` builds the engine, RHDL and the save system with plain .NET 8, without Unity, and runs the NUnit tests in about half a minute:

```bash
dotnet test Tools/EngineTests --filter "Category!=Benchmark"                                # tests
REWIRED_FORCE_INTERPRETER=1 dotnet test Tools/EngineTests --filter "Category!=Benchmark"    # same, on the IL2CPP path
dotnet test Tools/EngineTests --filter "Category=Benchmark"                                 # benchmarks
```

CI runs all three on every pull request that touches the engine. A pull request is merged only when they pass.

## Building the app

You need Unity 6 (the exact version is in `ProjectSettings/ProjectVersion.txt`, currently 6000.0.46f1).

```bash
git clone https://github.com/patyczak232323/Rewired.git
```

Then open the folder in Unity Hub.

Release builds run on GitHub Actions on self-hosted runners (`Tools/SelfHostedRunners` has the setup script). The workflows need `UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`, and for Android `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASS`, `ANDROID_KEYALIAS_NAME`, `ANDROID_KEYALIAS_PASS`.

- Every push to `main` builds every platform (`unofficial-build.yml`) and keeps the builds as artifacts of the run. The `android-unofficial` pre-release is updated only by running that workflow by hand on `main` with "publish" ticked.
- Changes to the engine run the engine tests (`engine-tests.yml`, see [Engine tests](#engine-tests)).
- `pages.yml` publishes the website in `site/` to GitHub Pages, with the browser build from the latest release under `play/`. It runs after every release and when `site/` changes.
- For a release: bump the version in `VERSION`, `Main.RewiredVersion` and `bundleVersion` in `ProjectSettings/ProjectSettings.asset`, merge to `main` and run `release.yml` (or push a `v*` tag matching `VERSION`).

## Sending a pull request

1. Fork the repository and create a branch from `main`.
2. Keep the change focused: one fix or feature per pull request.
3. Run the engine tests if you touched anything under `Assets/Scripts`.
4. Describe what changed and why, and how you checked it. Screenshots help for anything visible.

By contributing you agree that your contribution is released under the [MIT license](LICENSE).
