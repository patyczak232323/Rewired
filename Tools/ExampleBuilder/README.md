# Example builder

Makes the example projects in `Assets/Resources/BundledProjects` (Basics, Clock, Computer).

Every chip is written in `parts.py` the way you would draw it: the parts are placed on the
grid by hand, inputs on the left and outputs on the right, in columns in the order the
signals go through them. `rw.py` only does the tedious part: it lays the wires along the
grid with right angles (a signal that goes to several pins branches off its first wire,
as in the editor), keeps them from running over each other, and writes the files the game
reads. A few helpers say how a group of wires should run:

- `rail=x`: one signal runs down a vertical line at x and every pin takes a branch off it
- `hrail=y`: the same along a horizontal line (the clock and reset of the Clock)
- `bundle(...)`: many wires side by side, each turning in its own lane, in an order in
  which they do not cross (8-bit chips: split, eight gates, merge)

```
python3 Tools/ExampleBuilder/build.py              # all projects
python3 Tools/ExampleBuilder/build.py Computer     # one
python3 Tools/ExampleBuilder/build.py --preview DIR   # and a picture of every chip (needs Pillow)
```

The chips only use NAND gates and the built-in parts of the editor (split/merge, keys,
clock, pulse, ROM, displays); RAM, registers and counters are flip-flops made of NANDs.

## The Computer

`c8.py` has the instruction set, the assembler and a model of the CPU (the engine tests in
`Tools/EngineTests/Tests/ComputerExampleTests.cs` run the gate-level CPU against the same
model). `programs/snake.asm` is the game; the build writes it to the project as
`Programs/snake.txt`, one hex word per line with the assembly as a comment.
