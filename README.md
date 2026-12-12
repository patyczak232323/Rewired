<p align="center"><img src="Docs/logo.png" width="128" alt="Rewired logo"></p>

<h1 align="center">Rewired</h1>

<p align="center">
<b>Build a computer out of NAND gates. Then play Snake on it.</b><br>
A free, open-source digital logic simulator for Windows, Linux, Android and the browser.
</p>

<p align="center">
<a href="https://github.com/patyczak232323/Rewired/releases/latest"><img src="https://img.shields.io/github/v/release/patyczak232323/Rewired?label=release&color=f5c518" alt="Latest release"></a>
<a href="https://github.com/patyczak232323/Rewired/releases"><img src="https://img.shields.io/github/downloads/patyczak232323/Rewired/total?color=3b82f6" alt="Downloads"></a>
<a href="https://github.com/patyczak232323/Rewired/actions/workflows/engine-tests.yml"><img src="https://img.shields.io/github/actions/workflow/status/patyczak232323/Rewired/engine-tests.yml?branch=main&label=engine%20tests" alt="Engine tests"></a>
<a href="LICENSE"><img src="https://img.shields.io/github/license/patyczak232323/Rewired?color=22c55e" alt="MIT license"></a>
<a href="https://github.com/patyczak232323/Rewired/stargazers"><img src="https://img.shields.io/github/stars/patyczak232323/Rewired?style=flat&color=f59e0b" alt="Stars"></a>
</p>

<p align="center">
<a href="https://patyczak232323.github.io/Rewired/play/"><b>▶ Play in the browser</b></a> ·
<a href="https://github.com/patyczak232323/Rewired/releases/latest"><b>Download</b></a> ·
<a href="https://patyczak232323.github.io/Rewired/">Website</a> ·
<a href="README.pl.md">Po polsku</a>
</p>

<p align="center"><img src="Docs/images/snake-pix6.png" alt="Rewired with the Snake example open: a processor made of NAND gates drawing on a 64×64 screen" width="900"></p>

Rewired lets you start with a single NAND gate, wire gates into your own chips, pack those chips into bigger chips, and keep going until you have registers, RAM and a working CPU. The example projects are real computers built that way, and you can open any part of them and look inside, all the way down to the gates.

**Everything is simulated from NAND gates up.** There are no hidden behavioural models: a CPU in Rewired is the same circuit you would wire by hand. The engine is just fast enough that it doesn't feel like it.

## Why Rewired

- 🔩 **Real hardware, all the way down.** Every chip, from an adder to a whole processor, is made of NAND gates and the chips you built from them. Speed-ups never swap a chip for a shortcut that behaves differently; they are checked against the gate-level engine in the tests.
- ⚡ **Fast on big circuits.** An event-driven, deterministic simulator with JIT-compiled and lookup-table-cached chips runs 8-bit CPUs at thousands of clock ticks per second. [How it works](Docs/how-it-works.md).
- 🎮 **Or on the graphics card (experimental).** Through Vulkan, on NVIDIA, AMD or Intel, nothing to install: Settings > Simulation. It still simulates every gate; AUTO measures which is faster for your circuit.
- 🎯 **Same result every time.** All gates in a step switch together, so a circuit never depends on the order gates happen to be visited in. Latches, counters and CPUs behave predictably.
- 📝 **Describe chips in text.** RHDL, a small hardware description language, turns a few lines into an ordinary circuit you can open and edit.
- 🕹️ **Screen, keys and sound.** A 64×64 colour screen, keyboard inputs and a buzzer: enough to write games for hardware you built.
- 🐞 **Debugging tools.** Truth tables, breakpoints on pins, waveforms, replay and diagnostics for circuits that won't settle.
- 📤 **Export** to Verilog, SVG and PNG.
- 📱 **Runs everywhere.** Windows, Linux, Android (with a touch UI and on-screen keys) and any modern browser.

## Get it

| Platform | Download |
| --- | --- |
| 🌐 Browser | **[Play now](https://patyczak232323.github.io/Rewired/play/)**, nothing to install |
| 🪟 Windows | [`DLSRewired-Windows-x64.zip`](https://github.com/patyczak232323/Rewired/releases/latest/download/DLSRewired-Windows-x64.zip) |
| 🐧 Linux | [`DLSRewired-Linux-x86_64.zip`](https://github.com/patyczak232323/Rewired/releases/latest/download/DLSRewired-Linux-x86_64.zip) |
| 🤖 Android | [`DLSRewired-Android-arm64.apk`](https://github.com/patyczak232323/Rewired/releases/latest/download/DLSRewired-Android-arm64.apk) (experimental) |

On Linux, make it executable first: `chmod +x DLSRewired && ./DLSRewired`.

The app checks for new releases on startup and can update itself on Windows, Linux and Android. You can turn that off in Settings.

## Computers to take apart

Four example projects are installed the first time you start Rewired. Every one is NAND gates all the way down.

| Project | What it is |
| --- | --- |
| **Snake** | The PIX6 processor drawing on the 64×64 screen. Press run and steer with W A S D. |
| **PIX8** | An 8-bit computer built part by part: ALU with a hardware multiplier, 8 registers, RAM, a stack, subroutines, screen, keys and sound. It spins a 3D wireframe cube you turn with W A S D. |
| **CPU8** | An 8-bit single-cycle CPU with its own ROM and RAM. |
| **Core8** | An 8-bit processor core. |

PIX8's instruction set and an assembler for writing your own programs are in [`Tools/EngineTests/Fixtures/RHDL/PIX8`](Tools/EngineTests/Fixtures/RHDL/PIX8).

<p align="center"><img src="Docs/images/main-menu.png" alt="Start screen with recent projects and the example projects" width="700"></p>

## RHDL: chips in a few lines

Wiring a 16-bit adder by hand gets old fast. Describe it in RHDL and RHDL Studio builds an ordinary Rewired chip from NAND gates and your other chips. There's no separate runtime: the result is just a circuit.

```text
chip FullAdder
    in A, B, CIN
    out SUM, COUT

    ab = A xor B
    SUM = ab xor CIN
    COUT = (A and B) or (CIN and ab)
```

| RHDL Studio | What it builds |
|---|---|
| <img src="Docs/images/rhdl-studio.png" alt="An 8-bit ALU written in RHDL" width="440"> | <img src="Docs/images/rhdl-generated-alu.png" alt="The same ALU as a circuit in the editor" width="440"> |

RHDL has `and`, `or`, `xor`, `not`, `nand`, `nor`, `xnor`, `+ -`, comparisons and shifts, `if s then a else b` for muxes, bit ranges (`A[0..3]`), `join(...)` for buses, `for` loops, calls to other chips (`q, nq = DffBit(d, clk)`) and feedback for latches and registers.

## Coming next

Being worked on right now, not in a release yet:

- **A new look**: a cleaner editor and project screen, and a **Polish translation**.
- **PORT chip**: connect a circuit to real programs on your computer over TCP.
- **Programs from a file**: load a ROM image from disk and reload it when the file changes.
- **Faster big chips**: groups of similar NAND gates simulated side by side, still at gate level.
- **An experimental GPU engine** you can switch on in Settings.
- **New examples built by hand**: Basics, a Clock, and a Computer that plays Snake.

| New editor | New project screen |
|---|---|
| <img src="Docs/images/next/editor.png" alt="The new editor with the Snake project" width="440"> | <img src="Docs/images/next/projects.png" alt="The new project screen" width="440"> |

## Compared with Digital Logic Sim

Rewired is a fork of Sebastian Lague's [Digital Logic Sim](https://github.com/SebLague/Digital-Logic-Sim), the simulator from his *Exploring How Computers Work* videos. The editor and the project format still owe a lot to it. What's new is the simulator underneath (deterministic and much faster on big circuits), RHDL, the colour screen, debugging tools, Verilog export, the Android and browser versions, and the example computers.

Most DLS projects open fine. A circuit that relied on evaluation order or races may behave differently: one predictable answer beats whatever order the original happened to visit gates in. If a circuit clearly behaves wrong, [open an issue](https://github.com/patyczak232323/Rewired/issues/new/choose) and attach the project.

## Contributing

Bug reports, circuits that break the simulator, example projects and pull requests are all welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) for how to build Rewired, run the engine tests without Unity, and send a change.

- [How the simulator works](Docs/how-it-works.md): netlist, delta cycles, power-on, JIT and lookup tables, benchmarks, tests.
- [Release notes](Docs/releases)
- [Security policy](SECURITY.md)

## Status

Work in progress. The example projects run fine, but big stateful circuits can still hit bugs nobody has found yet. If you find one, please report it.

## Credits and license

Huge thanks to [Sebastian Lague](https://github.com/SebLague) for Digital Logic Sim, which this is built on.

MIT, see [LICENSE](LICENSE).

<p align="center"><sub>If you like Rewired, a ⭐ helps other people find it.</sub></p>
