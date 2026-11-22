# The Appa Compiler

*A guide to Appa, the Gata-to-C compiler behind GatOS and PawStack, written for someone who has never built a compiler and wants to end up able to fully understand it from the ground up.*

## About this document

**What it is:** A single-file edition of an 18-chapter series (Chapters 0 to 17). It follows one tiny Gata program from source text to a bootable image, stage by stage, then ends with a contributor's guide (source map, edit recipes, gotchas, tests) and a glossary.

**How to read it:** The recommended approach is in order, especially if you are new to compilers. Each chapter builds on the last. If you jump around, read Chapter 1 first (it introduces the example program and the vocabulary), and use the glossary in Chapter 17 whenever a word is unfamiliar. If you want to start contributing, Chapter 16 is the one to keep open.

**What it describes:** Appa 2.2.2. Every Gata sample in it compiles with that version, and the tokens, AST, IR and C shown for the example are that compiler's output, with the Densifier's `__gN` names translated back through the sourcemap. Blocks that are simplified sketches or pseudo-code are labeled as such.

## Contents

1. [Chapter 0: Introduction](#chapter-0-introduction)
2. [Chapter 1: The Pipeline](#chapter-1-the-pipeline)

---

# Chapter 0: Introduction

Welcome to the Appa documentation! This is your guide to how the Appa compiler works, from "what even is a compiler?" all the way down to "how does a `.g` file turn into a bootable ISO?"

If you have read the GatOS docs, you already know the deal. This is part technical guide, part tour. Nothing here assumes you have built a compiler before. Every time a piece of jargon shows up, we stop and explain it in plain words *before* we use it. If a word still feels fuzzy, there is a glossary at the very end (Chapter 17).

## So, what is a compiler anyway?

A computer's processor only understands one language: raw machine code, long strings of numbers. Nobody wants to write that by hand. So we write in a language humans can read, and use a program to translate it. That translating program is a **compiler**.

Think of a translator at the UN. A diplomat speaks in one language, the translator listens, understands the *meaning*, and speaks the same meaning in another language. A good translator does not swap words one by one. They understand the sentence first.

Compilers work the same way. A good compiler does not just do find-and-replace on your text. It:

1. **Reads** your text and splits it into meaningful pieces.
2. **Understands** the structure ("this is a function, it has two parameters, its body calls another function").
3. **Checks** that what you wrote makes sense ("you can't add a number to a banana").
4. **Writes** the same meaning out in the target language.

Appa does all four. The rest of this document is about *how*.

## What is Appa, specifically?

Appa is the compiler for **Gata**, a programming language built for writing operating-system-level code. If you read the GatOS introduction, you saw this stack:

```
      Your program (Gata)
               |
               v
 libgata (the standard library)
               |
               v
       GatOS (the kernel)
               |
               v
            Hardware
```

Appa is the thing that takes the top box and makes the whole stack into one bootable disk image. Together, those four projects are called **PawStack**: Gata (the language), Libgata (the standard library), GatOS (the kernel), and Appa (the compiler).

Appa is written in C# (.NET 10) and is about 23,000 lines of code. It runs on your computer, reads `.g` files, and produces a bootable `.iso` that you can run in an emulator like QEMU.

## Appa is a "transpiler" to C

Here is the single most important design decision in Appa:

> [!NOTE]
> **Appa does not produce machine code itself.** It translates Gata into **C**, and then hands that C to GCC (the standard C compiler), which does the hard work of producing machine code.

A compiler that translates from one *human-readable* language to another (instead of straight to machine code) is often called a **transpiler**, or a **source-to-source compiler**. The idea is not new. Early C++ compilers did exactly this: they translated C++ to C and let a C compiler finish the job.

Why do it this way?

* GCC is *very* good at optimizing. Writing your own machine-code generator that beats it is a years-long project.
* The kernel (GatOS) is already written in C, so Gata code and kernel code can sit side by side in the same build.
* The generated C is something a human can open and read when something goes wrong.

So the real picture is:

```
 .g files --> [ Appa ] --> .c / .h files --> [ GCC ] --> kernel.bin --> [ GRUB ] --> .iso
             (this doc)                    (not ours)                  (not ours)
```

This document is almost entirely about the first box.

## "Whole-program" compilation

There is one more big idea to know about, because it shapes everything: **Appa is a whole-program compiler.**

Most languages you may have used (C, Rust, Java) compile each file separately and then *link* the pieces together. Appa does not. It reads **every file in your project at once**, as one big program, and thinks about all of it together.

That has consequences you will see again and again:

* There are no header files and no "module interface" files. If file A imports file B, Appa simply reads both.
* Names are **global**: there are no namespaces (more on that in Chapter 5).
* Appa can throw away anything your program never uses (this is called *dead code elimination*, Chapter 10), and even skip entire subsystems of the kernel, because it knows exactly what the whole program does.

The tradeoff is that you can't compile a library on its own and ship a binary. For an OS-level toolchain where the goal is "one tiny, tight image", it is a good trade.

## Two targets: GatOS and Hosted

Appa can produce two kinds of output:

* **GatOS**: the full thing. It produces the C, compiles it with a cross-compiler, links it into a kernel, wraps it in an ISO with GRUB, and optionally boots it in QEMU.
* **Hosted**: it only writes out C files (`program.c` and `shared.h`). You compile them yourself with any C compiler, and the result runs as a normal program on your OS. This is great for testing language features without booting a VM every time.

The front half of the compiler (everything up to "write C") is identical for both. They differ in *what the environment file says* and in what happens after the C is written.

## The shape of the compiler

Appa is a **pipeline**: your program goes in one end, and at each stage it is transformed into a slightly different shape, closer to the final output. Each stage does *one job*.

Here is the whole thing on one page. Do not worry about the unfamiliar words, each one gets its own chapter:

```
 +------------------------------+
 |            Lexer             |   splits text into "words" (tokens)              Ch 3
 +---------------+--------------+
                 v
 +------------------------------+
 |            Parser            |   builds a tree from the tokens (the AST)        Ch 4
 +---------------+--------------+
                 v
 +------------------------------+
 |         ScopeBinder          |   gives every name a globally-unique identity    Ch 5
 +---------------+--------------+
                 v
 +------------------------------+
 |        Monomorphizer         |   stamps out a concrete copy of each generic     Ch 6
 +---------------+--------------+
                 v
 +------------------------------+
 |       SymbolCollector        |   records "what exists" (the symbol table)       Ch 7
 +---------------+--------------+
                 v
 +------------------------------+
 |         TypeResolver         |   the type checker; also builds the IR           Ch 8-9
 +---------------+--------------+
                 v
 +------------------------------+
 | Desugar -> CapabilityScan -> |
 | Dce -> Densifier             |   simplify, trim, rename                         Ch 10
 +---------------+--------------+
                 v
 +------------------------------+
 |          Ownership           |   inserts memory management and error handling   Ch 11-12
 +---------------+--------------+
                 v
 +---------+    +--------+
 | Emitter +--->+ Layout |          writes C and arranges it into files            Ch 13
 +---------+    +----+---+
                     v
            C files -> GCC -> ISO                                                  Ch 14
```

Two abbreviations in that diagram, so you are not left guessing: the **AST** is the *abstract syntax tree* (your program as a tree of nodes, still close to what you typed), and the **IR** is the *intermediate representation* (the compiler's own private version of the program, with every name resolved and every expression given a type). Both get a full chapter. Any other unfamiliar word is in the glossary in Chapter 17.

The stages are strictly in order. Each stage only has to understand the *output of the stage before it*, which is what makes a compiler of this size possible to understand at all.

## How these docs are organized

| Chapter | What it covers                                                                |
| ------- | ----------------------------------------------------------------------------- |
| **C0**  | This introduction                                                             |
| **C1**  | The pipeline in detail, and the example program we'll follow throughout       |
| **C2**  | Loading files and following imports                                           |
| **C3**  | The Lexer: text to tokens                                                     |
| **C4**  | The Parser: tokens to a tree                                                  |
| **C5**  | Scopes: giving every name a unique identity                                   |
| **C6**  | Generics and the Monomorphizer                                                |
| **C7**  | The Symbol Table and the compiler/runtime contract                            |
| **C8**  | The Type Resolver: checking meaning                                           |
| **C9**  | The IR: the compiler's private language                                       |
| **C10** | Cleanup passes: Desugar, CapabilityScan, DCE, Densifier                       |
| **C11** | Memory management: ARC and the Ownership pass                                 |
| **C12** | Error handling: `throws`, `try`, `catch`, `defer`                             |
| **C13** | Emitting C                                                                    |
| **C14** | The toolchain, the CLI, and `.gconf`                                          |
| **C15** | Diagnostics and the end-to-end recap                                          |
| **C16** | Working on the compiler: source map, recipes for common edits, gotchas, tests |
| **C17** | Glossary                                                                      |

> [!NOTE]
> You can read them in order and each one builds on the last, or jump to the chapter you care about. If you do jump, skim Chapter 1 first: it introduces the small example program and the vocabulary everything else uses.

## What I assume you know

Very little. It helps to have seen a programming language with functions and classes. It helps if you know roughly what C is. That's it. If you have never thought about how a compiler works, you are exactly who this is written for.

Ready? Let's meet the pipeline.

---

# Chapter 1: The Pipeline

In Chapter 0 we saw the compiler as a row of boxes. In this chapter we make that picture real: we meet the small Gata program we will follow through every stage, we look at the actual code that wires the stages together, and we establish the handful of ideas that the rest of the document leans on.

## Meet our example program

Reading about a compiler in the abstract is painful. So we will follow **one tiny program** from beginning to end and watch it change at every stage. Here it is:

```gata
import Console;
import Int;
import String;

class Counter {
    int n;
    func _init() { self.n = 0; }
    public void func Bump(int by) { self.n = self.n + by; }
    public int func Value() { return self.n; }
}

throws int func Half(int x) {
    if (x % 2 != 0) { throw; }
    return x / 2;
}

realm kernel {
    entry func Main() {
        let Counter c = new Counter();
        c.Bump(10);
        let int h = Half(c.Value()) catch { assign -1; };
        Console.PrintLine($"half={h}");
    }
}
```

It is small, but it was picked on purpose. It has:

* a **class** (`Counter`) with a field and methods: this exercises name handling and the type checker,
* an object created with **`new`**: this is where memory management (Chapter 11) kicks in,
* a function that can **fail** (`throws`) and a call that handles the failure (`catch`): this is Chapter 12,
* an **interpolated string** (`$"half={h}"`): a small feature that the compiler rewrites for us (Chapter 10),
* a **`realm kernel`** block with an **`entry func`**: this tells the compiler "this is where the kernel starts running".

A few bits of Gata syntax worth knowing before we go on:

* Types come *first*: `int func Half(int x)` means "a function returning `int`", and `let Counter c = ...` means "declare a variable `c` of type `Counter`".
* `self` is how a method refers to its own object (like `this` in Java).
* `throws` marks a function that may fail. `throw;` is how it fails. A caller handles failure with `catch { ... }`, and `assign -1;` inside the handler means "use `-1` as the result instead".
* `realm kernel { ... }` says that the code inside runs in the kernel (as opposed to `realm userspace`). More on realms in Chapter 5.

> [!NOTE]
> This program is my own invention, assembled from patterns in Appa's test fixtures (`tests/Fixtures/Boot/main.g`).

## The command that starts it all

You run Appa like this:

```
appa new hello        # make a new project folder
cd hello
appa build            # compile it
appa run              # compile it and boot it in QEMU
appa check            # only check for errors; produce nothing
```

The entry point is `Program.cs` in `src/CLI`. It looks at the first word you typed (`install`, `update`, `new`, `check`, `build`, `run`, `clean`) and jumps to the right handler. We'll talk about the whole command line in Chapter 14. What matters here is what `build` and `check` do in common: they both call a function named **`RunFrontEnd`**.

## Front end and back end

Compiler people split every compiler in two:

* The **front end** understands your program. It reads text, builds a structure, and checks it for mistakes. Its job ends when it has produced a clean, fully-understood, simplified version of your program.
* The **back end** takes that understood program and writes it out in the target language (C, for us).

This split is why `appa check` is cheap: it only runs the front end. If your program is wrong, you hear about it long before any C is written.

In Appa, the front end is everything up to and including `Ownership`, and the back end is `Emitter` + `Layout` (+ GCC and friends).

```
                      FRONT END                                     BACK END
 +-------------------------------------------------+      +--------------------------+
 | Load -> Lex -> Parse -> Bind -> Mono -> Collect +----->+ Emitter -> Layout -> GCC |
 | -> Resolve -> Desugar -> ... -> Ownership       |      |                          |
 +-----------------------------------------+-------+      +--------------------------+
                                           ^
                                `appa check` stops here
```

## What "RunFrontEnd" does

`RunFrontEnd` lives in `Program.cs`. In plain words it does this, in order:

1. **Transpile / load.** `Pipeline.Transpile` reads your entry file, follows every `import`, and parses each file. (Chapters 2, 3, 4.)
2. **Work out visibility.** `VisibleModules` figures out, for each file, which other files it is allowed to see. (Chapter 2.)
3. **Build the module.** `Pipeline.BuildModule` does the heavy lifting: scope binding, monomorphization, symbol collection, type resolution, and all the later passes. (Chapters 5 to 12.)
4. **Validate.** A handful of whole-program checks: does the environment file provide everything the runtime needs? Is there exactly one `entry func` in the kernel realm? And so on.

Then, if you ran `build`, `RunBuild` hands the result to the back end:

```csharp
// Program.cs (simplified)
var files = Layout.Compose(new Emitter(module, diag).Build(), module.Symbols);
```

Read this line from the inside out: make an `Emitter` over the finished program; ask it to `Build()` (it writes C into a set of in-memory buffers); then give those buffers to `Layout.Compose`, which arranges them into actual files.

## The heart of the front end: BuildModule

`BuildModule` is in `src/CLI/Pipeline.cs`, and it is the most important function to read if you want to understand how the pieces connect. Here is its core, trimmed down:

```csharp
for (int round = 0; ; round++) {
    programs.Clear(); programs.AddRange(pristine); diag.TruncateTo(mark);
    Mangler.BeginRound();
    new ScopeBinder(diag).Bind(programs, visible);
    var reqFile = new Monomorphizer(diag).Process(programs, seeds);
    collected = new SymbolCollector(diag).Collect(...);
    var resolver = new TypeResolver(...); module = resolver.Resolve(...);
    if (round >= MaxMonomorphizationRounds) break;
    int before = seeds.Count;
    foreach (var s in resolver.PendingInstantiations) if (seeded.Add(s.Key)) seeds.Add(s);
    if (seeds.Count == before) break;
}
ValidateCNames(module, diag);
if (diag.HasErrors) return (...);
module = new Desugar(collected.Sym, diag).Run(module);
var caps = new CapabilityScan(module).Run();
module = new Dce(module).Run();
var (dense, sourcemap) = new Densifier(module).Run();
module = new Ownership(dense).Run();
```

Notice that the first four stages are in a **loop**. Why would a compiler ever need to go around in a circle? Because of generics (Chapter 6). The short version: the type checker sometimes discovers "oh, we also need a `List[Foo]`" *after* the stage that creates those copies has already run. So the pipeline records what it discovered and **starts the round over**, up to six times, until nothing new turns up.

Each round starts from the pristine, freshly parsed program (`programs.AddRange(pristine)`) and throws away diagnostics from the previous round (`diag.TruncateTo(mark)`), so you never see the same error twice.

After the loop the stages run once each, in a fixed order:

| After the loop   | Job                                              |
| ---------------- | ------------------------------------------------ |
| `Desugar`        | rewrite fancy syntax into simpler syntax         |
| `CapabilityScan` | find out which OS features the program uses      |
| `Dce`            | delete everything the program never reaches      |
| `Densifier`      | shorten every name                               |
| `Ownership`      | insert memory management and error-handling code |

> [!CAUTION]
> The order of these last stages is not arbitrary. For example, `Densifier` must run *after* `Dce` (no point shortening names that are about to be deleted) and *before* `Ownership` (because `Ownership` invents new calls like `release(...)` and needs them to use the already-shortened names). Whenever you see an order in this pipeline, there's usually a "because".

## Diagnostics: how the compiler talks to you

All through the pipeline, stages report problems to one shared object, the **`DiagnosticBag`**. A *diagnostic* is just an error or warning message with a code (like `G005`), a message, and a location in your source.

Stages don't stop at the first problem. They add to the bag and keep going, so you see many errors at once. After certain stages the pipeline checks `diag.HasErrors` and bails out if there are any. We'll look at how the messages look and where the nice "did you mean...?" suggestions come from in Chapter 15.

There is one special case worth knowing now. If the **parser** hits an error, it stops (we'll see why in Chapter 4), and the pipeline then does `diag.TruncateTo(afterLoad)`: it throws away everything the later stages complained about. That's because later complaints would be nonsense computed from a half-read program, and showing them would just bury the real error.

## Five ideas to carry through the whole document

Before the deep dive, here are five ideas that explain a lot of Appa's design. When something later seems oddly specific, it's probably one of these:

1. **Every stage has one job and a clearly-defined input and output.** If you can say what goes in and what comes out, you understand the stage.
2. **Names are flat and global.** Appa rewrites names so that every declaration gets one unique name instead of looking things up through nested namespaces at the end.
3. **The compiler hardcodes no runtime names.** It never writes the name of the "allocate memory" function in its own source. Instead the *library* (libgata) tags a function with `@intrinsic(alloc)` and the compiler looks up whatever has that tag. This keeps the compiler separate from the OS. Chapter 7.
4. **Fancy features are rewritten into simple ones.** `match`, string interpolation, `throws`, `defer`... none of these exist in C. Appa lowers them into plain `if`, `goto`, and function calls before writing any C.
5. **The compiler only pays for what the program uses.** Dead code gets deleted and unused OS subsystems get left out of the kernel.

Next up: before the compiler can understand your program, it has to *find* it. That's Chapter 2.

---

