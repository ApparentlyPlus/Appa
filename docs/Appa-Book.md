# The Appa Compiler

*A guide to Appa, the Gata-to-C compiler behind GatOS and PawStack, written for someone who has never built a compiler and wants to end up able to fully understand it from the ground up.*

Author: u/ApparentlyPlus & Claude Opus 5.5

## About this document

**What it is:** A single-file edition of an 18-chapter series (Chapters 0 to 17). It follows one tiny Gata program from source text to a bootable image, stage by stage, then ends with a contributor's guide (source map, edit recipes, gotchas, tests) and a glossary.

**How to read it:** The recommended approach is in order, especially if you are new to compilers. Each chapter builds on the last. If you jump around, read Chapter 1 first (it introduces the example program and the vocabulary), and use the glossary in Chapter 17 whenever a word is unfamiliar. If you want to start contributing, Chapter 16 is the one to keep open.

**What it describes:** Appa 2.2.2. Every Gata sample in it compiles with that version, and the tokens, AST, IR and C shown for the example are that compiler's output, with the Densifier's `__gN` names translated back through the sourcemap. Blocks that are simplified sketches or pseudo-code are labeled as such.

## Contents

1. [Chapter 0: Introduction](#chapter-0-introduction)
2. [Chapter 1: The Pipeline](#chapter-1-the-pipeline)
3. [Chapter 2: Loading Files and Following Imports](#chapter-2-loading-files-and-following-imports)
4. [Chapter 3: The Lexer](#chapter-3-the-lexer)
5. [Chapter 4: The Parser and the AST](#chapter-4-the-parser-and-the-ast)
6. [Chapter 5: Scopes and Names](#chapter-5-scopes-and-names)
7. [Chapter 6: Generics and the Monomorphizer](#chapter-6-generics-and-the-monomorphizer)
8. [Chapter 7: The Symbol Table and the Compiler/Runtime Contract](#chapter-7-the-symbol-table-and-the-compilerruntime-contract)
9. [Chapter 8: The Type Resolver](#chapter-8-the-type-resolver)
10. [Chapter 9: The IR](#chapter-9-the-ir)
11. [Chapter 10: The Cleanup Passes](#chapter-10-the-cleanup-passes)
12. [Chapter 11: Memory Management and the Ownership Pass](#chapter-11-memory-management-and-the-ownership-pass)
13. [Chapter 12: Errors, `throws`, `try`/`catch` and `defer`](#chapter-12-errors-throws-trycatch-and-defer)
14. [Chapter 13: Emitting C](#chapter-13-emitting-c)
15. [Chapter 14: The Toolchain, the CLI and `.gconf`](#chapter-14-the-toolchain-the-cli-and-gconf)
16. [Chapter 15: Diagnostics and the End-to-End Recap](#chapter-15-diagnostics-and-the-end-to-end-recap)
17. [Chapter 16: Working on the Compiler](#chapter-16-working-on-the-compiler)
18. [Chapter 17: Glossary](#chapter-17-glossary)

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

# Chapter 2: Loading Files and Following Imports

Before Appa can understand your program, it has to find all of it. Your `main.g` probably says `import Console;`, and `Console.g` probably imports other things in turn. This chapter is about how Appa walks that web of files, what it hands to the next stage, and what "visible" means.

## Where does the walk start?

`Transpile` is handed a list of starting files, and `RunFrontEnd` builds that list from exactly **two** files:

```csharp
var inputFiles = new List<string> { Path.GetFullPath(envPath), Path.GetFullPath(entryPath) };
```

* The **environment file**: found by `Cli.ResolveInputs`, which asks `Pipeline.DiscoverEnv` for the project file marked `@environment` (or you pass `--env`).
* The **entry file**: by convention `src/main.g` (or you pass `--entry`).

> [!CAUTION]
> This is a gotcha worth remembering. Appa does **not** compile "every `.g` file in your folder". It compiles the two starting files and whatever they import, transitively. A file that nothing imports is simply never read: no errors from it, no code from it. If you add `src/helpers.g`, you must `import "src/helpers.g";` from somewhere in the import web.

## Imports come in two flavours

Look at the top of Appa's own boot test (`tests/Fixtures/Boot/main.g`):

```gata
import List;
import Console;
import Int;
import String;
import Math;
import "src/lib.g";
import "src/conc.g";
```

There are two different kinds of import here:

* **`import Console;`**: a bare name. This means "a module from the standard library (libgata)". Appa looks for `Console.g` in the libgata folder (that folder is found through the `--stdlib` option, or from where `appa install` put it).
* **`import "src/lib.g";`**: a quoted path. This means "one of *my own* files", relative to the project root.

In the AST (Chapter 4), both are the same kind of node, `ImportDecl(Name, IsPath, Span)`. The `IsPath` flag is the only difference.

## Walking the web: depth-first search

The function that does the walking is `Pipeline.Transpile`. It contains a small inner function called `Resolve` that does the following for one file:

```csharp
void Resolve(string path, string? from, TextSpan fromSpan)
{
    if (!visited.Add(path)) return;          // 1. already done? skip
    if (!File.Exists(path)) { /* error: file not found */ return; }
    string src = File.ReadAllText(path);     // 2. read it
    sources.Add(path, src);
    Program? prog = null;
    try { prog = new Parser(new Lexer(src).Tokenize()).ParseProgram(); }   // 3. lex + parse
    catch (ParseException ex) { diag.Error(...); }
    ...
    foreach (var imp in prog.Items.OfType<ImportDecl>())                   // 4. recurse on imports
    {
        string resolved = imp.IsPath ? Path.Combine(root, imp.Name)
                                     : ResolveLibgata(imp.Name, ...);
        edges.Add(resolved);
        Resolve(resolved, path, imp.Span);
    }
    imports[path] = edges;
    if (prog != null) ordered.Add((path, prog));   // 5. record, AFTER the imports
}
```

If you've seen a "depth-first search" of a graph before, that's exactly what this is. The picture for our example would be:

```
main.g                      # your entry file
|-- Console.g               # libgata
|   `-- String.g, Int.g     # whatever Console imports
|-- Int.g                   # libgata
`-- String.g                # libgata
```

A few details worth noticing:

1. **`visited` prevents loops.** If `A` imports `B` and `B` imports `A`, the second visit to `A` just returns. Files are compared case-insensitively.
2. **The file is read and parsed before its imports are followed.** That's how Appa learns what the imports *are*: they're nodes in the freshly parsed tree.
3. **A file is added to `ordered` only after all its imports are.** So the final list is in *dependency order*: libraries first, your `main.g` last. This post-order matters for stages that want to see a definition before its uses.
4. **A missing file is an error, not a crash.** The error is attached to the *importing* line (`from`, `fromSpan`), so you see a red underline under the `import` that failed.

> [!NOTE]
> Notice that the Lexer and Parser are already running here. In Appa there is no separate "lex everything, then parse everything" phase. Each file is lexed and parsed the moment it's loaded. That's why Chapters 3 and 4 come *after* this one but happen *during* it.

## What a parse error does to everything else

If a file has a syntax error, `ParseException` is thrown inside `Parser`, caught here, and turned into a diagnostic. That file's `prog` stays `null`, so it's not added to `ordered`, and the loop moves on to the other files.

Remember from Chapter 1: afterwards the pipeline cuts away any diagnostics produced after loading. That means that if even one file fails to parse, the later stages (which would be confused by a missing file) never get a chance to produce misleading follow-up errors.

## The output of loading

`Transpile` returns four things (a tuple):

| Thing       | What it is                                                                       |
| ----------- | -------------------------------------------------------------------------------- |
| `programs`  | A list of `(path, Program)`: every successfully parsed file, in dependency order |
| `attempted` | Every path we tried, including failures                                          |
| `imports`   | A graph: for each file, the list of files it directly imports                    |
| `diag`      | The `DiagnosticBag` that collected any problems so far                           |

`Program` is the root of the **AST** (abstract syntax tree), the "understood" form of one file. We'll build one in Chapter 4.

## "Visible" files

Here's a subtle but important rule. If `main.g` imports `Console.g`, can `main.g` use things from a file that `Console.g` imports?

Appa says yes, and this is what the next function, `VisibleModules`, computes:

```csharp
public static Dictionary<string, HashSet<string>> VisibleModules(
    Dictionary<string, List<string>> imports)
{
    var visible = new Dictionary<string, HashSet<string>>(...);
    foreach (var file in imports.Keys)
    {
        var seen = new HashSet<string>(...) { file };
        var stack = new Stack<string>([file]);
        while (stack.Count > 0)
            foreach (var dep in imports.GetValueOrDefault(stack.Pop(), []))
                if (seen.Add(dep)) stack.Push(dep);
        visible[file] = seen;
    }
    return visible;
}
```

For each file, it computes the **transitive closure** of its imports (a fancy phrase meaning: "the files it imports, the files *those* import, and so on, plus itself").

> [!NOTE]
> This is a design decision worth pausing on. In many languages, if A imports B and B imports C, A can't see C unless it imports C directly. In Gata, imports are transitive: importing a module gives you everything that module can see. It makes `import` lighter to use (importing one library gives you what it needs) at the price of less explicit dependencies.

Why is this set needed? Later, when the type checker meets a name like `Counter`, it needs to ask "is the file I'm in *allowed* to see where `Counter` was declared?" If not, it can give a much better error than just "not found": *"'Counter' is not in scope; import its module."* The `visible` dictionary is how it answers.

## Environments and validation

Right after loading, `RunFrontEnd` runs a few whole-program checks that need only the AST, such as `ValidateEnvironment`:

```csharp
var envs = programs.SelectMany(t => t.prog.Items.OfType<EnvironmentDecl>()...).ToList();
if (envs.Count == 0)
    diag.Error(Codes.File, ProjectWide, TextSpan.None, "no @environment file in the build", ...);
else
    foreach (var (path, span) in envs.Skip(1))
        diag.Error(Codes.File, path, span, "multiple @environment files; exactly one is allowed");
```

That introduces a concept we haven't met: the **environment file**. Every build must contain exactly one `.g` file marked `@environment`. It is the *bridge between Gata and the platform you are targeting*:

* For GatOS, it's `env.GatOS.g`. It includes the kernel's C headers and tells the compiler how to allocate memory (`_env_alloc` → `kmalloc`), print, panic, create processes, and so on.
* For a Hosted build, it's `env.hosted.g`, and the same functions are written using plain `libc` (`malloc`, `printf`...).

When you run `appa new`, the generated project gets its own `env.g`, copied from one of those templates. We'll come back to the environment's role in Chapter 7 (the compiler/runtime contract). For now, remember: **the compiler never contains the names of OS functions; the environment file supplies them.**

## Recap

* Appa reads the entry file, parses it, then recursively follows each `import`: a depth-first search with a `visited` set.
* A bare `import Foo;` means libgata; `import "path.g";` means a file in your project.
* The result is every parsed file in **dependency order**, plus an **import graph**.
* From the graph Appa computes, for each file, the set of files it may **see** (itself plus its transitive imports).
* Exactly one file must be the `@environment`.

Now, what happens inside that `new Lexer(src).Tokenize()` call? That's Chapter 3.

---

# Chapter 3: The Lexer

Your source file is just a long string of characters. To a computer, `let int h = 5;` is a pile of bytes: `l`, `e`, `t`, ` `, `i`, `n`, `t`... It has no idea that `let` is a keyword, that `h` is a name, or that `5` is a number.

The first job of any compiler is to chop that stream of characters into meaningful chunks. The program that does this is called a **lexer** (or "tokenizer" or "scanner"; they all mean the same thing), and each chunk it produces is called a **token**.

## An analogy: reading a sentence

When you read *"The cat sat."*, you don't process it letter by letter. Your brain instantly groups the letters into words: `The`, `cat`, `sat`, and a full stop. You don't yet know what the sentence *means* (that's the grammar, which is the next chapter), but you've turned a stream of letters into a stream of words.

The lexer does the same for code:

```
let int h = 5;                                       <-- what you wrote (a string)

[Let] [TInt] [Ident "h"] [Eq] [IntLit "5"] [Semi]    <-- what the lexer produces (a list)
```

Each token has three pieces of information (`Token.cs`):

```csharp
internal readonly struct Token(TK kind, string value, TextSpan span)
{
    public TK Kind { get; }      // what sort of token: Let, Ident, IntLit, Semi, ...
    public string Value { get; } // the actual text: "h", "5", ";"
    public TextSpan Span { get; }// where it was in the file: start position + length
}
```

* **Kind** is an `enum` called `TK` ("token kind"). There are around a hundred kinds. We'll see the groups in a moment.
* **Value** is the raw text the token was made from.
* **Span** is *where* the token lives in the original file: `TextSpan(Start, Length)`, which is a character offset and a length. This one is easy to forget about and is **critical**: it's how every error message later in the compiler can point a little `^^^^` at the exact spot you got wrong. Every AST node and every diagnostic carries a span that started life here.

## The Lexer's job: one function in a loop

The entire lexer is one class in `src/Syntax/Lexer.cs`, about 640 lines. Its outline is almost embarrassingly simple:

```csharp
public List<Token> Tokenize()
{
    while (_pp < src.Length) ReadOne();                          // read until the end
    _tokens.Add(new Token(TK.EOF, "", new TextSpan(src.Length, 0)));   // add an "end" marker
    return _tokens;
}
```

`_pp` is the "pen position": the next character to read. `ReadOne()` reads exactly **one token** (or skips one piece of whitespace or one comment) and advances `_pp`. When `_pp` reaches the end, we append a special `EOF` ("end of file") token. The parser relies on that marker so it never has to worry about running off the end of the list.

## What `ReadOne` does, in order

`ReadOne()` is a long chain of "does it look like X? then do X and return" checks. Reading it top to bottom tells you everything the lexer knows:

1. **Whitespace**: skipped, and no token is produced.
2. **`// comments`**: skipped to the end of the line.
3. **`/* comments */`**: skipped. If the closing `*/` never shows up, that's an error (otherwise an unclosed comment would silently swallow the rest of your file).
4. **`@annotations`**: `@intrinsic(...)`, `@preamble(...)`, `@extern`, `@environment`, `@keep`, `@builtin(...)`, `@shadows`. There are exactly seven; anything else is an error: *"unknown annotation '@foo'; expected '@intrinsic', ..."*.
5. **`native { ... }`** and **`native type Name { ... }`** and **`fields { ... }`**: more on these in a moment.
6. **Identifiers and keywords**: a word like `Counter` or `let`.
7. **Interpolated strings** `$"..."`.
8. **Plain strings** `"..."`, **characters** `'a'`, and **numbers**.
9. **Operators**, longest match first: `<<=` before `<<` before `<=` before `<`.
10. **Everything else**: single-character punctuation like `(`, `;`, `{`.

### Identifiers vs. keywords

Both `Counter` and `let` look the same to the lexer: a run of letters, digits and underscores. So it reads the whole word and then looks it up in a dictionary:

```csharp
private static readonly Dictionary<string, TK> Keywords = new()
{
    ["import"] = TK.Import,
    ["realm"]  = TK.Realm,
    ["class"]  = TK.Class,
    ["let"]    = TK.Let,
    ["int"]    = TK.TInt,
    ["throws"] = TK.Throws,
    ...
};
```

If the word is in the dictionary it becomes that keyword token; otherwise it's a plain `Ident`. That's why you can't name a variable `class`.

Types like `int`, `bool`, `char` have their own token kinds (`TInt`, `TBool`, ...), and there's one more catch-all, `TPrim`, for the "width-explicit" family (`int64`, `uint`, `byte`, `usize`, ...). Their actual spelling is kept in the token's `Value`.

### Operators: longest match wins

Consider `>>=`. If the lexer saw `>` and immediately emitted "greater-than", it'd get this wrong. It has to look ahead. So for each possible first character, it checks the longer possibilities first:

```csharp
case '>':
    if (Peek() == '>')
    {
        if (Peek(2) == '=') { Advance(3); Emit(TK.ShrEq, ">>="); return; }
        Advance(2); Emit(TK.Shr, ">>"); return;
    }
    if (Peek() == '=') { Advance(2); Emit(TK.GtEq, ">="); return; }
    break;
```

`Peek(n)` looks `n` characters ahead without consuming anything. Only when none of the longer forms match does it fall through to emitting a single `>`.

Simple one-character operators like `+`, `-`, `*`, `<`, `>`, `!` that have no special meaning to the parser all fall into one catch-all kind, `Punct`, with the actual character in `Value`. The parser then tells them apart by looking at that character. (So the `-` in `-1` is a `Punct` token, and the `1` is an `IntLit`. The parser decides it's a negation.)

## Two features that make the lexer less trivial

### 1. `native` blocks: C hiding inside Gata

Gata's standard library is partly written in Gata and partly in raw C, because at the bottom you have to talk to hardware. You'll see this in libgata files:

```gata
@intrinsic(retain)
void* func retain(void* p) native {
    if (p && ((gata_obj_ma*)p)->__rc != GATA_RC_STATIC)
        GATA_RC_INC((gata_obj_ma*)p);
    return p;
}
```

Everything inside `native { ... }` is **C code**, not Gata. Lexing it with Gata's rules would be a disaster (C has operators and syntax Gata doesn't). So when the lexer sees the word `native` followed by `{`, it calls `ReadBalanced()`: this scans forward counting `{` and `}` until the matching close brace, and returns the *entire raw text* in between as one token, `NativeContent`.

The compiler never looks inside that text. It copies it, byte for byte, into the generated C file at the right spot. (The one exception is a bit of word-substitution for generics in Chapter 6.)

`native type Name { ... }` works the same way, but it also needs the type's name. The lexer glues the name and the body together into a single token, separated by an unusual invisible character (`\x1F`), which the parser later splits apart:

```csharp
string body = ReadBalanced();
Emit(TK.NativeTypeDecl, tname + "\x1F" + body);
```

`fields { ... }` inside a class is a third case of the same trick.

> [!NOTE]
> There's a gotcha handled here: what if someone names a variable `native`? The lexer checks for the pattern *and* a following `{` or `type`. If it doesn't match, it rewinds (`_pp = start`) and treats `native` as a plain identifier. This "try it, and back out if it doesn't fit" move happens a lot in compilers.

### 2. Interpolated strings: the lexer is recursive

Our example has `$"half={h}"`. That's a string with a *piece of code* inside the braces. The lexer can't treat it as one blob, because `h` is a variable the later stages need to look up.

So `ReadInterp()` flattens it into a sequence of tokens:

```
$"half={h}"

   becomes:

[InterpStrStart] [StrLit "half="] [Punct "{"] [Ident "h"] [Punct "}"] [InterpStrEnd]
```

For the part between the braces, `ReadInterp` calls `ReadOne()` itself in a loop, recursively, so the code in the braces is tokenized with the exact same rules as code anywhere else. That means you can put full expressions in there, even nested strings. (A literal brace in the text is written `{{`. Also, an interpolated string must close on the same line it opens.)

Later, the parser sees this token pattern and builds a single `InterpStrExpr` node holding the parts (Chapter 4), and `Desugar` rewrites it into ordinary string concatenation (Chapter 10).

## Small details that avoid big bugs

* **Fractions:** a `.` only starts a fraction if it's followed by a digit. `3.5` is a float; `x.y` is member access; `3.Foo` doesn't confuse anyone.
* **Char literals:** `'a'` is turned straight into its numeric value (97) when lexed.
* **Escape sequences:** the lexer checks them and reports `BadEscape` for unknown ones. Unterminated strings, bad numbers and unterminated block comments each have their own error code too.
* **`::`** is its own token (`ColonColon`). It names "the root scope", which we meet in Chapter 5.

## What goes wrong, and how it's reported

The lexer can't recover from garbage. If it hits something it doesn't understand, it throws a `ParseException` containing the exact `TextSpan`, a code (`G044` for general syntax errors, `G046` for unterminated literals, `G047` bad escape, `G048` bad annotation, `G049` bad number) and an optional list of hints. Remember from Chapter 2: `Transpile` catches it, makes a diagnostic out of it, and moves on.

## Our example, tokenized

Taking just one line from our program:

```gata
let Counter c = new Counter();
```

becomes:

```
Let   Ident("Counter")  Ident("c")  Eq  New  Ident("Counter")  LParen  RParen  Semi
```

Nine tokens. There is no structure yet: just a flat list. Nothing says that `Counter c` is "the type and name of a variable", or that `new Counter()` is an expression. Putting structure back into the flat list is the parser's job. That's next.

---

# Chapter 4: The Parser and the AST

The lexer gave us a flat list of tokens. That's like a list of words with no punctuation structure: `Let Ident Ident Eq New Ident LParen RParen Semi`. We humans see "declare a variable named `c` of type `Counter`, set to a new `Counter`". The computer doesn't, yet.

The **parser** turns the flat list into a **tree** that captures how the pieces nest. It's the same thing you did in school when you diagrammed a sentence: *subject, verb, object*.

## Why a tree?

Consider `2 + 3 * 4`. As tokens it's flat: `2 + 3 * 4`. But it doesn't *mean* "add 2 and 3, then multiply by 4" (that'd be 20). It means "multiply 3 and 4, then add 2" (14). That's a fact about *structure*, and structure is naturally a tree:

```
        +
       / \
      2   *
         / \
        3   4
```

The multiplication is nested *inside* the addition. Evaluate from the bottom up and you get the right answer. Every program, however big, has this kind of nested structure: classes contain methods, methods contain statements, statements contain expressions, expressions contain smaller expressions. A tree is the natural way to hold all of it.

This tree has a name: the **AST**, or **abstract syntax tree**. "Syntax tree" because it follows the syntax of your code. "Abstract" because it throws away the boring details: punctuation like `;` and `{`, whitespace, comments. It keeps only the meaning-carrying structure.

## What AST nodes look like in Appa

The AST types live in `src/Syntax/Ast.cs`. They're C# `record`s (a compact way to define a plain data container). Every node carries a `TextSpan` saying where in the file it came from (remember Chapter 3: this is what makes pretty error messages possible).

There are four big families, each with a common base type:

| Family                 | Base type     | Examples                                                                                                                                   |
| ---------------------- | ------------- | ------------------------------------------------------------------------------------------------------------------------------------------ |
| Top-level declarations | `TopLevel`    | `ImportDecl`, `ClassDecl`, `FuncDecl`, `ContextDecl` (a `realm`), `ProcessDecl`, `EnumDecl`, `UnionDecl`, `NativeBlock`                    |
| Class members          | `ClassMember` | `FieldDecl`, `MethodDecl`, `OperatorDecl`, `FieldsBlock`                                                                                   |
| Statements             | `Stmt`        | `LetStmt`, `AssignStmt`, `IfStmt`, `WhileStmt`, `ForStmt`, `ReturnStmt`, `TryCatchStmt`, `MatchStmt`, `DeferStmt`, `ThrowStmt`             |
| Expressions            | `Expr`        | `IntLitExpr`, `IdentExpr`, `CallExpr`, `MemberAccessExpr`, `BinExpr`, `UnaryExpr`, `NewExpr`, `CastExpr`, `InterpStrExpr`, `CatchCallExpr` |
| Types                  | `TypeSpec`    | `NamedSpec` (like `int` or `List[int]`), `PtrSpec`, `ArraySpec`, `FuncSpec`                                                                |

A quick reminder on the difference between a **statement** and an **expression**, since it matters everywhere:

* An **expression** *produces a value*: `5`, `a + b`, `c.Value()`, `new Counter()`.
* A **statement** *does something* but doesn't itself have a value: `let int x = 5;`, `return x;`, `if (...) { ... }`.

The root of the tree for one file is a `Program`:

```csharp
internal record Program(TopLevel[] Items) { GenericUse[] GenericUses; bool HasScopedRefs; }
```

It's just the list of the file's top-level things. (`GenericUses` and `HasScopedRefs` are notes the parser makes for later stages; we'll meet them in Chapters 5 and 6.)

## A real example: the tree for one line

Take this line from our example:

```gata
let int h = Half(c.Value()) catch { assign -1; };
```

Here's the AST that comes out, drawn as an indented tree:

```
LetStmt
|-- Type:  NamedSpec "int"
|-- Name:  "h"
`-- Init:  CatchCallExpr
    |-- Call:  CallExpr
    |   |-- Callee: IdentExpr "Half"
    |   `-- Args:
    |       `-- CallExpr
    |           |-- Callee: MemberAccessExpr
    |           |   |-- Object: IdentExpr "c"
    |           |   `-- Member: "Value"
    |           `-- Args: (none)
    `-- Handler: Block
        `-- AssignValueStmt
            `-- Value: UnaryExpr (negate)
                `-- IntLitExpr "1"
```

Read it like an outline. A `let` statement declares an `int` named `h`. Its initial value is "a call to `Half` with `c.Value()` as an argument, with a catch handler attached". The handler is a block that says "use the value negative one".

The tokens `let`, `=`, `;`, `catch`, `{`, `}` are all gone. Their *meaning* is now captured by which node type we chose and how they're nested.

## How a parser works: recursive descent

There are many ways to build parsers. Appa uses the simplest and most readable: **recursive descent**. The name sounds scary, but the idea is natural:

> **Write one function for each kind of thing in the grammar. Each function reads the tokens it needs, calling the other functions for the pieces nested inside it.**

If a class contains methods, and methods contain statements, and statements contain expressions, then:

* `ParseClassDecl` calls `ParseClassMember` for each method,
* `ParseClassMember` calls `ParseMethodBody`, which calls `ParseBlock`,
* `ParseBlock` calls `ParseStmt` for each statement,
* `ParseStmt` calls `ParseExpr`, and so on.

The functions call each other, and because expressions can contain expressions (`(a + (b * c))`), some of them end up calling themselves, which is the "recursive" in the name. The tree's structure falls directly out of the shape of the call stack.

Here's the simplest function in the parser, the one that drives everything. It's genuinely this short:

```csharp
public Program ParseProgram()
{
    List<TopLevel> items = [];
    while (!At(TK.EOF)) items.Add(ParseTopLevel());
    return new Program([.. items]) { GenericUses = [.. _gu], HasScopedRefs = _scopedRef };
}
```

"Keep parsing top-level items until we run out of tokens." `ParseTopLevel` looks at the *current token* and decides which kind of declaration this must be:

```csharp
private TopLevel ParseTopLevel()
{
    if (At(TK.Import)) return ParseImport();
    if (At(TK.AtEnvironment)) { ... return new EnvironmentDecl(...); }
    ...
}
```

and so on: `class` → `ParseClassDecl`, `realm` → parse a realm block, anything that looks like a function → `ParseFreeFuncDecl`.

### The six little helpers

Almost every parser function is built from a handful of tiny helpers that read from the token array (`_tokens`) with a position `_pp`:

| Helper         | What it does                                                                |
| -------------- | --------------------------------------------------------------------------- |
| `Cur`          | Look at the current token, without consuming it                             |
| `Peek(n)`      | Look `n` tokens ahead                                                       |
| `At(kind)`     | Is the current token of this kind?                                          |
| `Try(kind)`    | If the current token is this kind, consume it and say yes; otherwise say no |
| `Expect(kind)` | Consume a token of this kind, or throw a syntax error                       |
| `Advance()`    | Consume whatever is current                                                 |

With these, parsing a free function's header reads almost like a description of the grammar:

```csharp
bool isEntry = Try(TK.Entry);              // optional 'entry'
bool isThrow = Try(TK.Throws);             // optional 'throws'
TypeSpec? ret = ParseOptionalReturnType(); // optional return type
Expect(TK.Func);                           // required 'func'
var name = Expect(TK.Ident).Value;         // required name
var generics = ParseGenericParamList();    // optional [T, U]
var parms = ParseParenParams();            // required (params)
```

Every `Try` is "optional", every `Expect` is "required". That's all there is to it.

## Expressions and the precedence ladder

Statements and declarations are easy to parse because they start with a keyword that tells you what's coming (`class`, `if`, `while`, `return`...). Expressions are the hard part, because `a + b * c` has no keyword to tell you how to group things. The answer is a rule called **precedence**: `*` binds tighter than `+`.

Recursive descent handles precedence with a neat trick: **one function per precedence level, with the lowest-binding operators at the top of the call chain.** Each level handles its own operators, and delegates to the next-tighter level for its operands.

Appa's ladder, from loosest to tightest:

```
ParseTernary                                             a ? b : c
`- ParseOr                                               ||
   `- ParseAnd                                           &&
      `- ParseBitOr                                      |
         `- ParseBitXor                                  ^
            `- ParseBitAnd                               &
               `- ParseEquality                          == !=
                  `- ParseRelational                     < > <= >=
                     `- ParseShift                       << >>
                        `- ParseAdditive                 + -
                           `- ParseMultiplicative        * / %
                              `- ParseAs                 x as int   (a cast)
                                 `- ParseUnary           -x  !x  ~x
                                    `- ParsePostfix      x++  x.y  x[i]  f(x)  f(x) catch {}
                                       `- ParsePrimary   literals, names, (parens), new ...
```

Here's why this works. To parse `2 + 3 * 4`:

1. We enter at the top and descend all the way down to `ParsePrimary`, which reads `2`.
2. Back up in `ParseMultiplicative`: is the next token `*`? No, it's `+`. So `2` is returned up.
3. In `ParseAdditive`: next token is `+`. Consume it, then parse the right side by calling **`ParseMultiplicative`** again.
4. That descends again, reads `3`, sees `*`, consumes it, parses the right side (`4`) and builds `3 * 4`.
5. Back in `ParseAdditive`, it builds `2 + (3 * 4)`.

The multiplication ended up nested *inside* the addition, simply because `ParseMultiplicative` sits *below* `ParseAdditive` on the ladder, and so got first crack at the tokens. No special-casing needed: **the order of the functions *is* the precedence table.**

> [!NOTE]
> Notice that the `as` cast (e.g., `total as int`) binds *tighter* than `*`. So `a * b as int` is `a * (b as int)`. That's a language design choice reflected directly in where `ParseAs` sits on the ladder.

`ParsePostfix` is where the Gata-specific `catch` lives. After it parses a call like `Half(...)`, it checks whether the next token is `catch`, and if so wraps the call in a `CatchCallExpr`. That's how `Half(c.Value()) catch { ... }` ends up as a single expression.

## Making it safe: depth limits

Recursive descent has a classic problem: a hostile (or accidental) input like `((((((((((...` with thousands of open parens would make the parser call itself thousands of times deep, and crash the compiler with a stack overflow. Appa guards against it:

```csharp
private int _depth;
private const int MaxDepth = 200;

private void EnterDepth() { if (++_depth > MaxDepth) Fail("nested too deeply"); }
private void ExitDepth() { _depth--; }
```

The recursive functions call `EnterDepth()` on the way in and `ExitDepth()` on the way out. Nest more than 200 levels deep and you get a clean "nested too deeply" error instead of a crash.

## Error handling: one error, then stop

The parser **gives up at the first syntax error**. It throws a `ParseException` (the same one the lexer uses), and that's the end of that file.

Why not keep going and report more errors? Because after a syntax error, the parser has lost its place. A missing `}` early on would make every following line look wrong, producing a flood of confusing nonsense errors. Many compilers do clever "error recovery" to resync, but it adds a lot of complexity. Appa trades "more errors per run" for "the one error you do see is trustworthy".

What Appa spends its effort on instead is making that single error message *excellent*. A surprising fraction of the parser's 2,300 lines exists purely to improve diagnostics. A few real examples from the source:

* Writing `public` on a free function (which means nothing) triggers a dedicated message: *"'public' has no meaning on a free function"* with hints: *"a free function is already visible to every file that imports this one"*.
* Writing the return type *after* the parameters produces *"return type goes before 'func', not after the parameter list"*.
* If a statement looks like `int x = 5;` (a type, a name, `=`), `LooksLikeMissingLet` spots the pattern and adds the hint *"missing 'let'?"*.
* If you write `Foo {` where a process declaration was expected, it suggests *"did you forget 'process' before 'Foo'?"*.

This is a big part of what makes a compiler feel friendly. The pattern is always the same: notice the specific mistake, say what you saw, suggest the fix.

## A tricky case: `a[b]` is two different things

Gata uses square brackets for both **indexing** (`list[3]`) and **generic types** (`List[int]`). When the parser sees `Foo[Bar]`, it can't tell which is meant without more information. Is `Foo` a generic type with argument `Bar`, or a variable `Foo` indexed by variable `Bar`?

The solution is a technique called **speculative parsing**: guess one, and if it doesn't work out, rewind and try the other.

`ParseBracketed` takes a snapshot of the parser's position (a `Mark`), tries to read it as a generic type, and if that fails, restores the snapshot (`Rewind`) and reads it as an index instead. Because the parser's whole state is just an integer position into an array, rewinding is trivial and cheap. This is one of the real payoffs of splitting lexing from parsing: the tokens sit in an array, so you can always step backwards.

## Two bookkeeping jobs on the side

While building the tree, the parser also notes down two facts that later stages need and would otherwise have to hunt for:

* **`GenericUses`**: every place you wrote something like `List[int]`, recorded as a `GenericUse(Base, Args, Span)`. The Monomorphizer (Chapter 6) uses this list as its to-do list.
* **`HasScopedRefs`**: set to true if you ever wrote a scope qualifier (like `kernel.Config`, Chapter 5), so the ScopeBinder knows whether this file needs a rewrite pass.

## Recap

* The parser turns the flat token list into an **AST**: a tree where nesting shows structure.
* Appa uses **recursive descent**: one function per grammar rule, calling each other.
* Expressions are parsed with a **precedence ladder**, a chain of functions where tighter-binding operators sit lower.
* There is a depth limit to avoid stack overflows, and the parser stops at the **first error** but works hard to make that error message useful.
* The output is a `Program`: the AST for one file, plus notes for later stages.

At this point, Appa has one `Program` per file. But the tree still has plain names in it: `Counter`, `Half`, `Value`. The next stages must work out what each of those names *refers to*. First: making sure no two different things share the same name. On to Chapter 5.

---

# Chapter 5: Scopes and Names

By now Appa has one AST per file, full of names: `Counter`, `Half`, `Value`, `Main`. A very large part of what a compiler does is answering one question over and over:

> **"This name here: what does it refer to?"**

That's called **name resolution**. This chapter covers the first, structural half of it: how Appa decides which *declarations* exist and what each is globally called. The second half (looking up a name *at a use site*, and checking types) belongs to the type checker in Chapter 8.

## First, what is a "scope"?

A **scope** is a region of code in which a name means a particular thing. You already know scopes from everyday programming:

```gata
int func F() {
    let int x = 1;
    if (true) {
        let int x = 2;    // a *different* x, in the inner scope
    }
    return x;             // the outer x: 1
}
```

Inner scopes can see out, but outer scopes can't see in. When a name appears, you look in the innermost scope first, then the next one out, and so on, until you find it. This is the same idea as looking for your keys: pockets, then the bag, then the desk, then the house.

Most of the scopes in a program (inside a function body, inside an `if`) are handled by the type checker as it walks through the code. What we're discussing in this chapter is the *bigger* scopes: the ones that organize **declarations**.

## Gata has a flat namespace, mostly

Many languages let you organize code in namespaces: `System.Collections.List`, `std::vector`. Gata mostly doesn't. In Gata, a class called `Counter` is just `Counter`, visible to every file that imports the file it's in. That's it. No `MyCompany.Utils.Counter`.

This was a deliberate simplification that suits whole-program compilation: every name is globally unique, so the compiler never has to track "which Counter?".

But there's one place where the language *does* have something namespace-like, and it's special to operating-system code: **realms**.

## Realms and processes

An OS has two very different worlds in it:

* **The kernel**: runs with full power over the hardware. It manages memory, schedules everything, talks to devices.
* **Userspace**: where ordinary programs run, with restricted privileges.

Gata makes this split explicit in the language:

```gata
realm kernel {
    entry func Main() { ... }       // the kernel's starting point
}

realm userspace {
    foreground process App {
        thread Main { entry func Run() { ... } }
    }
}
```

A `realm` block says "everything declared in here belongs to the kernel (or userspace)". A `process` goes inside a realm and groups **threads**, each with its own `entry func`.

So you can end up with the same *written* name in different places. For example, both the kernel realm and userspace might want to declare their own helper called `Config`, or two different processes might each have a `State` variable. In a purely flat namespace they would collide.

Appa's answer: **give each realm and process its own scope, and make declarations inside them unique by decorating their names**.

## The scope tree

The scopes form a small tree. This tree is built by `ScopeBinder` (in `src/Semantics/ScopeBinder.cs`), using a data structure called `ScopeTree` (`ScopeTree.cs`):

```
(root)          # ordinary top-level declarations
|-- kernel      # "realm kernel { ... }"
|   |-- ProcA   # "process ProcA" inside the kernel realm
|   `-- ProcB
`-- userspace   # "realm userspace { ... }"
    `-- App
```

Each scope has an integer ID (`ScopeId`; the root is 0). A key trick is **interning**: no matter how many `realm kernel { }` blocks you write, in however many files, they all land in the *same* scope:

```csharp
public ScopeId Intern(ScopeId parent, string segment, Realm realm)
{
    if (_index.TryGetValue((parent.Value, segment), out var existing)) return existing;
    ...
}
```

"Interning" just means "look it up first; only create it if it's new." So three separate files can each add to `realm kernel`, and they're all adding to one kernel scope.

## Making names unique: qualification

Here is the core move. Each scope has a **suffix**:

| Scope                   | Suffix      |
| ----------------------- | ----------- |
| root                    | *(none)*    |
| `kernel` realm          | `@kernel`   |
| process `P` in `kernel` | `@kernel$P` |

When a declaration lives in a scope, `ScopeTree.Qualify(scope, name)` glues the suffix onto its name:

```csharp
public string Qualify(ScopeId s, string name)
{
    if (s.IsRoot) return name;           // root names are untouched
    string q = name + Suffix(s);
    _qualified[q] = new QualifiedName(s, name);   // remember how to undo it
    ...
    return q;
}
```

So a `class Config` declared inside `realm kernel` is renamed (internally!) to `Config@kernel`. The one declared in userspace becomes `Config@userspace`. They're now different, globally-unique names, and **from this point on, nothing else in the compiler has to know about scopes**. It just sees flat, unique names. That's the whole design: do the scoping work once, up front, then forget about it.

> [!NOTE]
> Notice the line `if (s.IsRoot) return name;`. If your program doesn't use anything scoped, none of the names change at all, and the generated code is exactly what it would've been before scopes existed. A comment in the source even says that. Programs that don't use a feature don't pay for it.

Of course, that `@` can't appear in a C identifier. When the name eventually becomes C, `Mangler.Sanitize` replaces the suffix with a short hash-based token (`Config_s1a2b3c4d`). The `_qualified` dictionary exists so that when an *error message* needs to print a name, Appa can turn `Config@kernel` back into a friendly `kernel.Config` instead of showing you internals.

## What ScopeBinder actually does

`ScopeBinder.Bind` runs as the very first semantic step. In order:

1. **Build the tree.** For every `realm` block in every file, intern its scope, and for every `process` inside it, intern a child scope.
2. **Record declarations.** For each declaration (class, function, enum, union...) inside a scope, note "scope S declares written name N, which is globally known as Q" in a `ScopeIndex`.
3. **Check hygiene.** Run `CheckShadowing` and `CheckOneMeaningPerName` (more below).
4. **Rewrite.** Walk the AST and replace written names with qualified ones: both in the declarations themselves *and* wherever a type is mentioned. This is done in **two sweeps**, because a declaration can refer to a sibling that's declared further down the same block.

If nothing at all is scoped and nobody wrote a scope qualifier (`HasScopedRefs`, remember that flag from the parser), step 4 is skipped entirely.

For the rewriting, the binder reuses a general-purpose tree-walking helper that the Monomorphizer (next chapter) also uses: the `SubstitutionContext`. It's a good example of Appa's style: write one careful AST walker, then reuse it for different substitutions.

## Lookup: walking outward

When code inside `realm kernel` writes `Depth()`, which `Depth` does it mean? `ScopeIndex.Resolve` answers by walking **outward**:

```csharp
public string? Resolve(ScopeId from, string written)
{
    for (var s = from; ; s = tree.Parent(s))
    {
        if (_byScope.TryGetValue(s, out var names) && names.TryGetValue(written, out var q)) return q;
        if (s.IsRoot) return null;
    }
}
```

Start in the current scope. Does it declare `written`? If so, done. If not, go to the parent. Repeat until the root. If nothing claims it, return `null`, which means "it's an ordinary root-scope name; the normal lookup handles it".

This is the process-then-realm-then-root rule from earlier. And it is **one-directional**: scopes look *outward*, never *inward* or *sideways*. A kernel function can't reach into userspace's declarations by accident.

## Shadowing needs permission: `@shadows`

What if the same name is declared at two levels? Look at a real example from Appa's test suite:

```gata
int func Depth() { return 1; }          // root

realm kernel {
    @shadows int func Depth() { return 2; }    // kernel's own version
    entry func Main() { ... Depth() ... }      // sees the kernel one
}
```

Inside the realm, `Depth()` means `Depth@kernel`, which **shadows** the root `Depth` (it hides it from the code inside the realm).

Gata's rule is that shadowing must be *said out loud*, and the check works in **both directions**:

* If you declare `Depth` in a realm while an outer `Depth` is visible (in the root, an enclosing scope, or an imported file) and you did *not* write `@shadows`, `CheckShadowing` raises an error: *"'Depth' shadows the 'Depth' declared in ..."*, with the hint *"write '@shadows' before it if displacing that name is deliberate"*.
* If you *did* write `@shadows` but there's nothing outside to shadow, that's an error too: *"'Depth' is marked '@shadows' but nothing outside ... declares it"*. A stale annotation is a lie, and the compiler won't let it sit there.

That prevents a very annoying class of bug: you add a function to a realm, it happens to match some far-away name, and silently changes which function a nearby call goes to.

The test comment in the source describes the nice property: *"each level's Depth() is a different function, picked by where the call is written"*, and it all resolves at compile time with no runtime cost.

`CheckOneMeaningPerName` is a companion rule about a single scope: inside one scope, a written name can't be a *type* and also a *function* (or any other mismatched pair), since its meaning would then depend on where you read it. Two functions with the same name are fine (those are **overloads**), and two types with the same name is a plain "duplicate" error, but both are reported elsewhere. (`ScopeTree.SetKind` records "a type", "a function", "a generic type" for each qualified name to make this check possible.)

## Written qualifiers

Sometimes you want to name a specific scope's version explicitly. Gata lets you write the scope path: `kernel.Depth()`, or `::Depth()` to say "start from the root". That's what the `::` token (`ColonColon`) from Chapter 3 is for.

There's one rule about qualifiers, and it's captured in a single tiny function:

```csharp
// True when 'outer' is 'inner' or encloses it.
public bool Encloses(ScopeId outer, ScopeId inner) { ... }
```

You may write a qualifier that names the scope you're in *or one of its ancestors* (outward is a "disambiguator"). You may **not** name a sibling or child scope (inward would be "a new way to see into a sibling"). The comment says exactly that. This keeps realms properly separate.

## Two independent axes: names vs. visibility

There's a conceptual trap worth flagging because it'll show up again at emission time:

* **The name axis** is what we've discussed: scopes that keep *names* from clashing.
* **The visibility axis** (`Visibility { Shared, Kernel, User }`) answers a different question: *which generated C file does this thing end up in?* Kernel code goes in `kmain.c`, userspace code in `uproc.c`, and library code usable by both can be shared.

A process lives in a realm and *inherits* the realm's visibility instead of declaring its own. `ScopeTree.RealmOf` walks up the tree until it finds a scope that declares one. The two axes are deliberately independent, so a change to one doesn't ripple into the other.

## What's in our example

Our `Counter` class and `Half` function are at the root. They're unchanged. `Main` is in `realm kernel`, so conceptually it lives in the kernel scope; it's an `entry func`, which gets special treatment (its C name will be a fixed value that the boot code looks for; see Chapter 13).

If you want to see the scope system in its full glory, the best real-world example is the Boot fixture's `@shadows` test, which declares `Depth` at four levels.

## Recap

* A **scope** is a region where names mean specific things; scopes nest and lookups walk outward.
* Gata's namespace is **flat**, except for **realms** and **processes**, which are scopes.
* `ScopeBinder` interns the scope tree, records declarations, checks shadowing (`@shadows`) and one-meaning-per-name, and **rewrites names to globally unique ones** (`Name@kernel`, `Name@kernel$P`).
* After this, no later stage needs to know about scopes; names are flat and unique.
* Name uniqueness (the *name* axis) and which-C-file (the *visibility* axis) are separate.

Names are now unambiguous. The next problem: what do we do about generics?

---

# Chapter 6: Generics and the Monomorphizer

This is the chapter with the scariest-sounding word in the whole compiler: **monomorphizer**. By the end of it you'll be able to explain it to a friend, and I promise it is much simpler than it sounds.

## The problem generics solve

Suppose you need a list of integers. You write a `IntList` class. Next week you need a list of strings, so you copy-paste it into `StringList`. Then a list of `Counter`s... You see where this is going. The code is identical except for the type.

A **generic** lets you write the code once, with a placeholder for the type:

```gata
class List[T] {
    T*  data;
    int length;
    int cap;

    public int func Length() { return self.length; }
    public T func Get(int i) { ... }
    ...
}
```

That `[T]` says "this class is parameterised over some type, which I'll call `T`". Then at the point of use you pick the type:

```gata
let List[int]     numbers = new List[int]();
let List[Counter] counters = new List[Counter]();
```

(This is a real excerpt: Gata's standard list is `libgata/List.g`.)

## The problem *for the compiler*

C has no generics. A C struct has fixed, concrete field types. There's no way to write "a struct with a field of type *some type to be decided later*". So, to emit C, Appa must turn `List[T]` into something concrete.

There are two broad strategies in the compiler world:

1. **Type erasure.** Compile one version of the code that works for any `T` by treating every `T` as an opaque pointer (what Java does).
2. **Monomorphization.** Make one separate, concrete **copy** of the code for each distinct type it's used with (what C++ templates and Rust do).

Appa uses the second, because it has no runtime to do the erasure bookkeeping and because the copies can be compiled as tight, type-specific C.

**Monomorphization**, then, is just a fancy word:

> *mono* = one, *morph* = form. "Turning a many-shaped (poly-morphic) generic into many **one-shaped** concrete copies."

And **the Monomorphizer** is simply the compiler stage that does the copying. That's the full mystery.

## A picture

Given:

```gata
class Box[T] {
    T value;
    public T func Get() { return self.value; }
}

let Box[int]    a = new Box[int]();
let Box[String] b = new Box[String]();
```

the Monomorphizer rewrites the *program itself* so it's as if you'd written:

```gata
class Box_int {
    int value;
    public int func Get() { return self.value; }
}

class Box_String {
    String value;
    public String func Get() { return self.value; }
}

let Box_int    a = new Box_int();
let Box_String b = new Box_String();
```

The generic template `Box[T]` disappears. In its place are two ordinary classes, with names made by joining the base name and the type arguments with underscores (`Box` + `int` → `Box_int`). The naming rule lives in one place, `Mangler.GenericInstance`:

```csharp
public static string GenericInstance(string baseName, IReadOnlyList<string> args)
{
    var sb = new System.Text.StringBuilder(baseName);
    foreach (var a in args) sb.Append('_').Append(a);
    ...
}
```

A nested use such as `List[List[int]]` works by composition: first `List_int` is stamped, then `List_List_int` uses it as its argument.

> [!NOTE]
> After this stage, the rest of the compiler almost never has to think about generics at all. That is the entire point: *push the complexity into one pass, and hand everyone downstream plain, concrete types*. This is a theme you'll see again.

## How the Monomorphizer finds its work

The Monomorphizer lives in `src/Semantics/Monomorphizer.cs` (1,100 lines). Its entry point is `Process`, and it works in five steps.

### Step 1: collect the templates

First, find every generic **class** or **union** declaration (the ones with `[T, ...]` after the name). Each is stored as a `Template` in a dictionary by name. Things it checks on the way: no template declares the same parameter twice (`class Pair[T, T]`), and no two templates share a name.

### Step 2: collect the uses (the "to-do list")

Remember from Chapter 4 that the parser jotted down every `Name[Args]` it saw as a `GenericUse`. Now the Monomorphizer sorts them into three buckets:

* **Direct uses**: concrete, ready to stamp. `List[int]`, `Box[String]`.
* **Skipped uses**: appear inside a generic *function* and mention that function's parameter (like `List[T]` inside `Foo[T](...)`). They can't be stamped yet because `T` isn't known. Those are handled later (see below).
* **Deferred uses**: appear inside a generic *class* and mention *its* parameter. For example, inside `class Foo[T]` you write `List[T]`. This can't be stamped until `Foo[int]` is stamped and `T` means `int`. The use is parked, tagged with its owner, and **replayed** when the owner gets stamped.

### Step 3: process a worklist

Now a classic **worklist** (queue) algorithm. A queue starts with all the direct requests. Repeatedly:

1. Take one request off the queue, e.g. `List[int]`.
2. If it's already been done, skip it (`done` set).
3. Sanity-check it: right number of arguments? (`WrongArgCount`), and `void` is not allowed as a type argument.
4. **Instantiate** it: clone the template and substitute `T` → `int`.
5. If the stamped class was an "owner" of any deferred uses, rewrite those uses with the now-known arguments and push them onto the queue.

Step 5 is why a queue is needed: stamping one class may reveal that you need another. `Foo[int]` might contain `List[T]`, which becomes `List[int]`, which might contain `Optional[T]`, which becomes `Optional[int]`, and so on. The loop runs until the queue is empty. This is a **breadth-first** traversal of "who needs whom".

### Step 4: how stamping works

`Instantiate` builds three small maps: type parameter to the concrete type (as a Gata type, as a syntax tree, and as a C type). Then it walks the template's whole AST using the `SubstitutionContext` (the same tree-walker from Chapter 5), replacing every occurrence of `T`.

That covers *signatures* (return types, parameter types), *field types*, and *method bodies* (statements). There's also one place where it's done textually: **native C bodies**. Recall that a `native { ... }` block is raw C that the compiler doesn't parse. If it mentions `T`, the only option is word-for-word replacement:

```csharp
// Substitutes type parameters in raw native C text, replacing whole words that match a
// type parameter with its concrete C type. Native bodies are the one place where
// substitution is textual. Everything else is rewritten structurally.
public string SubWords(string text) { ... }
```

Note "whole words": replacing `T` inside `Total` would be a disaster, so it only replaces `T` as an entire identifier.

### Step 5: replace the templates

Finally, the program is edited: each template is **removed** from its file and the stamped concrete copies are **hoisted** into the file's top (so they're declared before use). That is `Strip(...)` in the source. Realm and process blocks are descended into too, so a template declared inside one is handled correctly.

After `Process` returns, your program has no generic classes or unions left, just ordinary ones named `List_int`, `Box_String`, etc.

## The wrinkle: generic *functions*

So far we've covered generic classes and unions. But Gata also has generic **functions** and **methods**:

```gata
public T func Max[T](T a, T b) { if (a < b) { return b; } return a; }
```

(Real code, from `libgata/Algorithms.g`, where it is a method of `module Algorithms`.) You can call `Algorithms.Max(3, 5)` without ever writing `Max[int]`, because the compiler **infers** that `T` must be `int` from the arguments.

That inference requires knowing the *types* of the arguments, and the Monomorphizer runs *before* types are known; figuring those out is the TypeResolver's job (Chapter 8). So generic functions are not stamped by the Monomorphizer. The TypeResolver stamps them **on demand**, the moment it sees a call and infers the type arguments.

This creates a puzzle. Imagine `Max[T]` internally uses a `List[T]`. When the TypeResolver stamps `Max[int]`, it suddenly needs `List[int]`, a generic *class* that the Monomorphizer has already finished with. The Monomorphizer cannot go back and add it, because it's already done.

## The solution: go around again

Here's where the loop from Chapter 1 pays off. When the TypeResolver discovers a new class instantiation it needs, it doesn't try to patch things. It records it as a **`GenericSeed`**, a little note saying "please also stamp `List[int]`":

```csharp
internal readonly record struct GenericSeed(string Base, string[] Args, TextSpan Span, string File)
```

Back in `Pipeline.BuildModule`:

```csharp
foreach (var s in resolver.PendingInstantiations) if (seeded.Add(s.Key)) seeds.Add(s);
if (seeds.Count == before) break;      // nothing new? we're done
```

If there are new seeds, the pipeline throws the round's results away, starts again from the pristine parsed program (**with** the seeds added to the Monomorphizer's to-do list), and goes through binding, monomorphization, symbol collection and type resolution once more. This time `List[int]` exists up front. If the new round discovers still more seeds, go around again. The cap is `MaxMonomorphizationRounds = 6`; after that Appa stops looping.

It's the compiler equivalent of "I'll run the experiment again now that I know what I was missing". It's simple, a little wasteful, and extremely hard to get wrong, which is why it was chosen over trying to make the stages talk back and forth mid-run.

## Errors in generics

One nice detail: a stamped instance is a *copy*. If your template has a type error (say, `Foo[T]` calls a method `T` doesn't have), you don't want the identical complaint repeated once per `Foo[...]` instantiation. So when the type checker is working on a stamped instance, diagnostics are deduplicated per `(instance, code, message)` (`DiagnosticBag.InstanceScope`). One mistake, reported once.

And when a bad instantiation is rejected (say, wrong number of type arguments), the Monomorphizer calls `Mangler.MarkGenericFailed(...)`, so that a later "type `Foo_x` doesn't exist" error doesn't pile on top of the real one. This is the same "suppress the cascade" instinct we've seen already.

## Recap

* A **generic** is code written once with a placeholder type; **monomorphization** makes one concrete copy per distinct use (`List[int]` → `List_int`).
* The **Monomorphizer** is the stage that does it for generic **classes and unions**, using a worklist that also handles generics-inside-generics.
* Templates are **removed** from the program, replaced by their concrete copies.
* Generic **functions and methods** are stamped later by the TypeResolver, with inference.
* When it discovers new class instantiations, it leaves **seeds**, and the pipeline loops back (up to 6 rounds) so the Monomorphizer can create them.

The program now contains only concrete classes, enums, unions and functions. Next the compiler builds the index of everything that exists.

---

# Chapter 7: The Symbol Table and the Compiler/Runtime Contract

After the Monomorphizer, the program is made of concrete things with unique names. Now the compiler does something that looks boring but is important: it builds a **directory** of everything that exists.

This chapter has two halves. First, the directory itself (the symbol table). Second, one of Appa's most elegant design choices: how the compiler talks to the standard library and the operating system **without hardcoding a single one of their names**.

## Part 1: The symbol table

### What is a symbol table?

Imagine arriving at a huge office building. Before you can deliver anything, you need the directory in the lobby: *"Counter: 3rd floor. Half: 5th floor. ..."*. A **symbol table** is that directory for your program: a lookup structure which answers questions like:

* Is there a class called `Counter`? What file is it in?
* Does `Counter` have a field `n`? What's its type?
* Does `Counter` have a method `Bump`? What parameters does it take? Is it static? Does it `throws`?
* Is there a free function called `Half`? Are there several overloads?

Why build it in advance, instead of checking declarations as we go? Because of **forward references**. In Gata, as in most languages, you can use a function before the line where it's defined:

```gata
void func A() { B(); }     // B is used here...
void func B() { ... }      // ...and defined here
```

If the type checker walked the code top to bottom and only noted declarations as it met them, it would complain at `B()`. So the compiler makes **two passes**:

1. **Pass 1 (this stage): collect declarations.** Walk the whole program but look *only* at declarations; record what each is and its signature, ignoring bodies.
2. **Pass 2 (the TypeResolver, next chapter): check bodies.** Now every name has an entry in the directory.

### The collector

`SymbolCollector` (`src/Semantics/SymbolCollector.cs`) does pass 1. Its core is a method called `P1Top` ("pass 1, top-level item") that handles each kind of declaration:

```csharp
private void P1Top(TopLevel item, string file)
{
    switch (item)
    {
        case NativeBlock nb:   ... ScanNativeForStructs(nb.Body.C); break;
        case NativeTypeDecl nd: P1NativeType(nd, file); break;
        case ClassDecl cd:     P1Class(cd, file); break;
        case ContextDecl ctx:  foreach (var i in ctx.Items) P1Top(i, file); break;   // realm: recurse
        case ProcessDecl proc: foreach (var i in proc.Items) P1Top(i, file); break;  // process: recurse
        case FuncDecl fd:      P1Func(fd, file); break;
        case ExternFuncDecl ed: P1Extern(ed, file); break;
        case EnumDecl ed:      ... _sym.RegisterEnum(ed.Name, enumNames); break;
        case UnionDecl ud:     ... _sym.RegisterUnion(ud.Name, [.. ud.Variants]); break;
    }
}
```

For a class, `P1Class` registers the class and then each member: fields, methods and operators. Along the way it catches the declaration-level mistakes. A few real ones:

* Declaring the same type twice → *"type 'Counter' is already declared"*.
* A field and a method sharing a name → *"'Counter' already declares a member 'n'"*.
* Two methods with the same name **and** the same parameter types → *"already declares 'Bump' with the same parameter types"*. (The same name with *different* parameter types is fine; those are **overloads**.)
* A `module` (a stateless bag of functions) declaring a field → *"modules are stateless; use a class for instance state"*.

Notice `SignatureKey.Of(md.Name, md.Params)`. To tell whether two methods are "the same", the collector builds a key from the name plus the parameter types, then checks for duplicates in a set.

The result of all this is a `SymbolTable` object, which will be threaded through the rest of the compiler.

## Naming for C: the `AssignCNames` step

Each symbol also needs a **C name**: the identifier it will have in the generated C. The rules (all in `Mangler.cs`) are simple and predictable:

| Gata thing                              | C name                   |
| --------------------------------------- | ------------------------ |
| class `Counter`                         | `gata_Counter`           |
| method `Counter.Bump`                   | `gata_Counter_Bump`      |
| free function `Half`                    | `gata_Half`              |
| allocator for class `Counter`           | `new_Counter`            |
| destructor of `Counter`                 | `gata_Counter__dtor`     |
| the kernel `entry func`                 | `gata_kernelspace_main`  |
| private free function in file F         | `gata_f<hash of F>_Name` |
| enum member                             | `gata_Color_Red`         |
| result type for a `throws int` function | `Result_int`             |

The word for transforming names like this is **mangling**. And look at what happens with overloads. If `combine(int, int)` and `combine(int64, int64)` both exist, they can't both be `gata_combine`. So the parameter types get appended: `gata_combine_int_int` and `gata_combine_int64_int64`.

That has a subtle consequence which explains the code's order: **a function's final C name depends on whether it's overloaded, which you can't know until you've seen every declaration.** So `AssignCNames()` is called only at the very end of `Collect`, once the whole directory is complete:

```csharp
public CollectionResult Collect(List<(string path, Program prog)> programs)
{
    foreach (var (path, prog) in programs)
        foreach (var item in prog.Items) P1Top(item, path);
    _sym.AssignCNames();      // ← only now do we know which are overloaded
    return new CollectionResult(...);
}
```

> [!NOTE]
> You'll later see (Chapter 10) that most of these readable names are replaced with short tokens like `__g7` by the Densifier. So why bother with nice mangling? Because it makes the compiler's own debugging output readable, and because some names (like entry points, `@keep` functions and C-visible externs) are preserved exactly.

## Part 2: The contract between the compiler and the runtime

Here's a problem. To compile `new Counter()`, the compiler must emit C that allocates memory. To handle reference counting, it must emit calls to "retain" and "release". To print debug text it must call the platform's print function.

The lazy approach: hardcode those names inside the compiler: `"kmalloc"`, `"gata_retain"`, and so on. That works, but now the compiler is welded to one kernel and one standard library. Want to port to another OS? Change the compiler. Want a different memory allocator? Change the compiler.

Appa takes the opposite approach, and states it in a comment at the top of `Runtime.g`:

> *"The compiler holds no literal runtime C names, it emits whatever symbol carries each `@intrinsic(role)`."*

### Roles and intrinsics

Appa defines a small, closed list of **roles**: jobs it needs done by *someone*. It's a fixed vocabulary in `SymbolTable.cs`:

| Role                                                   | The job                                                               |
| ------------------------------------------------------ | --------------------------------------------------------------------- |
| `alloc`                                                | allocate some raw memory                                              |
| `obj_header`                                           | the little record at the start of every object (refcount, destructor) |
| `obj_init`                                             | fill in a fresh object's header                                       |
| `retain`                                               | "+1": someone else holds this object                                  |
| `release`                                              | "-1": free the object if nobody holds it any more                     |
| `stringify_int`, `_long`, `_uint`, `_float`, `_char`   | turn a number/char into text (for string interpolation)               |
| `env_debug`, `env_panic`                               | print a debug message; crash with a message                           |
| `env_proc_create`, `env_proc_hide`, `env_thread_spawn` | create processes/threads                                              |
| `env_read`, `env_key_read`, `env_key_pending`          | read input; read one key; ask whether a key is waiting                |
| `env_alloc`, `env_time`                                | allocate from the platform; read the clock                            |

Then, **libgata** (the standard library, written in Gata) fills each role by tagging a function with an `@intrinsic(role)` annotation. This is the actual code from `libgata/Runtime.g`:

```gata
@intrinsic(retain)
void* func retain(void* p) native {
    if (p && ((gata_obj_ma*)p)->__rc != GATA_RC_STATIC)
        GATA_RC_INC((gata_obj_ma*)p);
    return p;
}

@intrinsic(release)
void func release(void* p) native {
    if (!p) return;
    gata_obj_ma* o = (gata_obj_ma*)p;
    ...
    if (GATA_RC_DEC(o) == 0) {
        if (o->__dtor) o->__dtor(p);
        _env_free(p);
    }
}
```

When the compiler needs to emit "retain this object", it asks the symbol table "who has the `retain` role?" and writes out *that function's C name*:

```csharp
// SymbolTable
public string? IntrinsicOrNull(string role) => Intrinsics.TryGetValue(role, out var n) ? n : null;
```

The collector fills the `Intrinsics` dictionary in `BindIntrinsics` as it meets annotations. It also guards the contract: an unknown role (`@intrinsic(banana)`) is an error, and binding one role to two different functions is an error.

The beauty is the independence this gives:

* Want a different reference-counting scheme (say, atomic counters)? Change libgata. The compiler doesn't care.
* Want to check that the standard library is complete? The compiler can verify *every role the runtime needs is filled* (`ValidateIntrinsics`: "reference counting needs the whole set: alloc, retain, release, obj_header, obj_init").

### The layers: libgata, then the environment

Two layers fill in the roles:

```
 compiler --asks for-->   @intrinsic(alloc)    <-- libgata (Mem.g)
                                  | calls
                                  v
                             _env_alloc        <-- environment file (env.GatOS.g / env.hosted.g)
                                  | calls
                                  v
                          kmalloc / malloc
```

Here is `libgata/Mem.g`:

```gata
@intrinsic(env_alloc)
@extern void* func _env_alloc(usize n);
@extern void func _env_free(void* p);

@intrinsic(alloc)
void* func alloc(usize n) {
    return _env_alloc(n);
}
```

`@extern` says "this function exists in C somewhere; I'm only declaring its shape". The one who actually defines `_env_alloc` is the **environment file**, in a `@preamble` block of native C. From `envs/env.GatOS.g`:

```c
#ifdef GATA_CAP_MEM
static inline void* _env_alloc(size_t n) { return kmalloc(n); }
static inline void  _env_free(void* p)   { kfree(p); }
#else
...
```

and from `envs/env.hosted.g`:

```c
static inline void* _env_alloc(size_t n) { return malloc(n); }
static inline void  _env_free(void* p)   { free(p); }
```

Same libgata, same compiler, different environment: kernel allocator on GatOS, ordinary `malloc` on a hosted build. That's the whole portability story. The environment file is called the **floor** for this reason: it's the lowest layer, the one that touches the real platform.

> [!CAUTION]
> A mistake in the environment file would otherwise only show up as a baffling C-compiler/linker error far downstream. So the pipeline runs `ValidateFloor`, which checks that every `_env_*` function the program actually references is defined in the environment's `@preamble`. It turns a puzzling link error into a clear message: *"the active environment's @preamble provides no definition of '_env_x'; add one (the environment file, not your Gata source, is incomplete)"*.

There's a small subtlety in `FloorName`: for the `env_*` roles, an unbound role is *not* an error. The compiler falls back to a canonical default name (`_env_dbg`, `_env_panic`, ...), because libgata binds those from files that a program might not import.

```csharp
public string FloorName(string role) => IntrinsicOrNull(role) ?? Roles.FloorDefault(role);
```

### Built-in types: `@builtin`

A related trick applies to types. Gata has a first-class `String` type, and string literals need to know which C struct a string is. Instead of hardcoding it, `libgata/String.g` declares:

```gata
@builtin(String)
class String { ... }
```

The `@builtin(name)` annotation says "this class *is* the compiler's String". There are four such names: `String`, `StringBuilder`, `Process`, `Thread`. The first two matter for interpolated strings (Chapter 10); the last two are opaque handles resolved to a bare pointer.

### Lifecycle methods

One last small contract: the compiler knows exactly two method names that it calls on your behalf, held in the `Lifecycle` class:

* **`_init`**: the constructor. Called by the generated allocator right after the object is created. (Our `Counter` has one.)
* **`_deinit`**: the finalizer. Called by the generated destructor just before an object's fields are released.

Everything else about a class is just ordinary methods.

## Recap

* The **symbol table** is the program's directory, built in a first pass (`SymbolCollector`) so that forward references work.
* The collector also catches **declaration-level errors**: duplicates, fields vs. methods, stateful modules, double-bound intrinsics.
* C names are assigned **last** (`AssignCNames`), since overload status affects them. Names are **mangled** predictably (`gata_Counter_Bump`).
* The compiler hardcodes **no runtime names**. It has a closed set of **roles**, filled by libgata via `@intrinsic(role)`, which in turn rest on an **environment file** that touches the real platform.
* `@builtin` and `Lifecycle` are two more small contracts of the same flavour.

The program is now fully catalogued. The next stage is the big one: checking that the code actually makes sense.

---

# Chapter 8: The Type Resolver

This is the biggest stage in the compiler: `TypeResolver.cs` alone is over 5,000 lines, more than a fifth of Appa. It's where your program stops being "text that parses" and becomes "code that makes sense".

It does three jobs at once, which is why it's so large:

1. **Name resolution**: for every name in a function body, work out what it refers to.
2. **Type checking**: make sure every operation is used on the right kinds of values.
3. **Translation into the IR**: produce the compiler's internal, fully-understood representation of the program (the subject of Chapter 9).

It also acts as a **linter**: it warns about code that is legal but suspicious (unused variables, unreachable code, shadowed names).

## What is "type checking"?

A **type** says what kind of thing a value is: a whole number, a piece of text, a `Counter`. Type checking is catching nonsense *before* the program runs:

```gata
let int x = "hello";        // a piece of text is not a whole number
let int y = c.Frobnicate(); // Counter has no method called Frobnicate
let int z = Half(1, 2);     // Half takes one argument, not two
```

Without a type checker these would crash at runtime, or worse, quietly do the wrong thing. For OS code, "worse" can mean corrupting kernel memory. So Appa is strict and does this checking at compile time.

> [!NOTE]
> "Resolving" a name means connecting a *use* to its *declaration*. When the checker sees `c.Bump(10)` it works out: `c` is a local variable of type `Counter` → `Counter` has a method `Bump` → it takes one `int` → `10` is an `int` ✓ → the call returns `void`. All that reasoning happens in a few dozen lines of resolver code.

## The shape of the code

The resolver works top-down, mirroring the shape of a program. The entry point is `Resolve`:

```csharp
public IrModule Resolve(List<(Program prog, string file)> programs)
{
    var module = new IrModule(...);
    foreach (var (prog, file) in programs)
        CollectFuncTemplates(prog.Items, Realm.None, file);          // note generic function templates

    foreach (var (prog, file) in programs)
    {
        _fileScope = visible.GetValueOrDefault(file, [file]);        // what can this file see?
        var ctx = new ResolveCtx(file, Realm.None, ...);
        foreach (var item in prog.Items)
            ResolveTop(item, ctx, module);                           // one top-level item at a time
    }
    DrainGenericInstances(module);                                   // stamp generic functions that were called
    return module;
}
```

From there it fans out, each function calling the next level down:

```
Resolve
`-- ResolveTop                # class? function? enum? realm? process?
    |-- ResolveClass
    |   |-- ResolveMethod
    |   `-- ResolveOperator
    |-- ResolveFreeFunc
    |-- ResolveProcess
    |   `-- ResolveThreadEntry
    |-- ResolveEnum, ResolveUnion
    `-- ResolveBlock          # the body of every function
        `-- ResolveStmt       # let? if? for? match? try? ...
            `-- ResolveExpr   # literal? name? call? binary op? new? ...
                `-- ResolveIdent, ResolveCall, ResolveBin, ResolveMemberAccess, ResolveNew, ...
```

If you've read Chapter 4, this should look familiar: it's *another* recursive descent, but instead of walking tokens it's walking the AST.

## The context object: remembering where we are

As the resolver descends, it must remember lots of things. What file are we in? Are we inside an `unsafe` block? Inside a `throws` function? Inside a static method (no `self`)? Inside a loop (so `break` is legal)? What's the function's return type?

All of this travels in one immutable record called **`ResolveCtx`**. Each time the resolver enters something, it makes a modified *copy* with `with`:

```csharp
var fctx = ctx.WithFunc(fd.Name).WithStatic(true).WithThrowsFunc(fd.Throws).PushScope(isParams: true);
foreach (var p in fd.Params) fctx.Locals.Declare(p.Name, ResolveType(p.Type), p.IsRef);
var (body, native) = ResolveBodyOrNative(fd.Body, fctx, ret);
```

Reading that: "make a context for inside a free function: it's static, it's `throws` or not as declared, and open a new scope containing the parameters. Declare each parameter as a local. Then resolve the body in that context."

The `Locals` is a **scope stack** (the nested-scope idea from Chapter 5, but for local variables): entering a `{` block pushes a scope, leaving pops it. `Locals.Lookup("c")` searches innermost to outermost. `Locals.DeclaredHere("x")` tells you if `x` is already declared in the *current* scope (for catching duplicates).

## Resolving a name

Look at `ResolveIdent`, which handles a bare name like `c` or `Half`. The order in which it searches is a statement about the language:

```csharp
var local = ctx.Locals.Lookup(name);                       // 1. a local variable or parameter?
if (local != null) return new IrVar(name, local, ...);
if (_processState.TryGetValue(name, out var slot)) ...     // 2. a process-level variable?
if (ClassInScope(name)) return new IrVar(name, IrTypes.ClassRef(name));   // 3. a class name?
var fsym = LookupFreeFuncVisible(name);                    // 4. a free function?
if (fsym != null && FuncInScope(fsym)) { ... }
```

**Local → process variable → class → free function.** Inner beats outer, as we'd expect. And if nothing matches, the resolver doesn't just say "not defined". It tries to give the *most useful* message:

* It's a field you forgot `self.` on → *"'n' is a field; write 'self.n'"*
* It's a class that exists but isn't visible from this file → *"'Counter' is not in scope; import its module"* (this is where the `visible` sets from Chapter 2 pay off)
* Otherwise → *"'foo' is not defined"*.

(Elsewhere, such as an unknown method, the resolver adds "did you mean...?" hints using `Suggest.Hints`, which finds the closest real names by edit distance. We'll look at that in Chapter 15.)

Note `ClassInScope(name)`. A class can exist in the program but be in a file you haven't imported. The resolver checks the `_fileScope` (this file's visible-set) so it can distinguish "doesn't exist" from "exists, but you can't see it".

## Resolving a call, and overloads

`ResolveCall` is the longest of the expression handlers because there are so many kinds of calls: `obj.Method(args)`, `Class.StaticMethod(args)`, `Union.Variant(args)` (constructing a union), a bare `f(args)`, calling a function pointer stored in a variable, generic calls with inference, and `File.Function(args)`.

For our line `c.Bump(10)`, it takes the `MemberAccessExpr` path:

1. Resolve the object (`c`) to get its type: `Counter`.
2. Look up `Counter.Bump` in the symbol table (Chapter 7). If missing → *"'Counter' has no method 'Bump'"* + suggestions from the actual method names.
3. Check it's an instance method (not static) and that it's accessible (a `private` member can't be used from outside).
4. Resolve the arguments, pick the overload, check each argument fits.
5. Build an IR call node.

### Picking among overloads

If there are several functions with the same name, which one does a call mean? Appa scores each candidate by **conversion cost** and picks the cheapest:

```csharp
private static int? ArgConvCost(IrExpr arg, IrType to)
{
    var from = arg.Type;
    if (from == to) return 0;                                   // exact match: free
    if (numeric to numeric)
        return NumRank(from) <= NumRank(to) ? 1 : 2;            // widening costs 1, narrowing costs 2
    ...
    return null;                                                // incompatible: not a candidate
}
```

So with the Boot fixture's

```gata
int   func combine(int a, int b)       { ... }
int64 func combine(int64 a, int64 b)   { ... }
```

a call `combine(i, i)` with two `int`s costs `0 + 0 = 0` for the first overload and `1 + 1 = 2` for the second (widening `int` to `int64`). The first wins. If two candidates tie on the lowest cost, the call is *ambiguous* and it's an error (`G015`). If none fit at all, *"no overload of 'combine' matches (...)"* (`G016`), and the message lists the argument types you actually passed.

## Operators and numbers

`ResolveBin` handles binary operators (`+`, `==`, `&&`, `<`, ...). Reading its `if` chain from the top tells you what Gata can do:

* `+` where either side is a `String` → string concatenation (calls the String class's `+` operator, converting the other side to a string).
* Comparing with `null` → allowed for references and pointers.
* A **class with an operator overload** (`operator +`) → rewrites to a call of that operator's function.
* Pointer ± number → only inside `unsafe`.
* `&&` / `||` → both sides must be `bool`.
* Comparing two unions of the same type → a call to a generated structural-equality function (`WarnOnUnionComparison` also raises a warning here).
* `<`, `>`... → numeric only.
* `&`, `|`, `^`, `<<`, `>>` → integers only.
* Plain arithmetic → both sides must be numeric.

For arithmetic between different number types (`int` + `int64`), Appa uses **numeric rank** to find the common type (the wider of the two), then **inserts explicit casts** so both sides are converted to it:

```csharp
IrType t = NumRank(left.Type) >= NumRank(right.Type) ? left.Type : right.Type;
return new IrBinOp(be.Op, InType(left, t), InType(right, t), t);
```

`InType` wraps an operand in an `IrCast` only if its type differs. The comment on it is telling: *"so the operation runs in the domain Gata said it would rather than the one C's promotions pick."* C has its own sometimes-surprising rules for mixing integer sizes. Appa doesn't trust them, and makes the conversions explicit in the IR so the generated C does exactly what the Gata rules say.

Also checked along the way, as warnings or errors: division by a literal zero, shifting by too many bits, mixing signed and unsigned in a comparison, and adding two `char`s (which almost always means you wanted a string).

## `let` and type inference

`ResolveLet` shows the interplay between a declared type and an initializer:

* `let int h = ...` has a declared type: resolve the initializer **expecting** that type, then check it's assignable.
* `let h = ...` has no type: infer it from the initializer. Appa won't infer from `null` ("cannot infer a type for 'x' from 'null'") or from a `void` call.

A throws call needs special handling. Its type is not `int` but "a result that might be an `int` or an error". In `ResolveLet` you'll see `init.Type is IrResultType rt ? rt.Inner : init.Type`: when inferring, we want the *inner* type (`int`). And there's a check specific to `catch`: if the handler might finish without giving a value for the variable, you get *"this 'catch' handler can finish without supplying a value for 'h'"* with the hint *"end every path with 'assign <value>;'"*.

Finally, `let` checks scope hygiene: a duplicate in the same scope is an error, a clash with a parameter is an error, but shadowing a variable from an *outer* block is only a **warning**.

## Poison: avoiding avalanches of errors

Here's a problem every type checker faces. Suppose you misspell a variable:

```gata
let int total = cuont + 1;      // 'cuont' is undefined
```

After reporting "`cuont` is not defined", what type does `cuont` have? If the checker picked `int`, it'd carry on quietly, fine. But if it said "unknown type", then `cuont + 1` would be flagged, then `total`'s initializer, then everything using `total`... one typo producing fifty errors.

Appa's solution: an **error type**, also called a *poison* value. A bad expression gets the special type `IrType.Error` (or `NamedSpec.Poison`). Rules ignore poison:

```csharp
var left = ResolveExpr(be.Left, ctx);
var right = ResolveExpr(be.Right, ctx);
if (left.Type.IsError || right.Type.IsError) return Poison(be.Span);    // already reported; stay quiet
```

and in the conversion functions: `if (from.IsError || to.IsError) return 0;` (it fits anything). The first error is reported; everything that depends on it silently becomes poison too. This is the same "don't pile on" principle we saw in the Monomorphizer, and it's the reason Appa can safely report many *independent* errors in one run.

## Linting, throws placement, and definite assignment

Beyond strict correctness, after each function body is resolved, `CheckResolvedBody` runs the "quality" checks:

* **Unused variables** and **unreachable code** (statements after a `return`).
* **Missing return** on some path in a non-void function.
* **Definite assignment**: using a variable that might never have been given a value (`let int x; ... use(x)`).
* **Throws placement**: a call to a `throws` function must either be handled with `catch`, be inside a `try`, or be in a function that is itself `throws` (so the error can propagate). `ForbidNestedThrows` rejects `f(g())` where both throw, since the order of failure would be ambiguous. We'll see why in Chapter 12.

Warnings can be promoted to errors with the `--werror` flag.

## Process variables

One Gata-specific detail: a `process` can have variables shared by all its threads. In the IR those become **statics** (global variables) plus a generated initializer function. The resolver tracks which have been initialized so far (`_processStatePending`) so it can tell you *"process variable 'x' is read before it is initialised"* if you use one before its declaration line.

## The output: IR

Every `Resolve*` method returns an IR node, not an AST node. For example, `ResolveCall` for `c.Bump(10)` returns an `IrInstanceCall` carrying the receiver (`c`), the **final C name** of the function chosen (`gata_Counter_Bump`), the return type (`void`), and the already-checked arguments. The ambiguity is gone: there's no more "which Bump?". There's just one concrete function and its arguments.

That's the real accomplishment of this stage: **every decision that needed context has been made, and recorded in the IR**.

## Recap

* The TypeResolver does name resolution, type checking, linting, and builds the IR, all in one recursive walk over the AST.
* It threads an immutable **context** (`ResolveCtx`) with a **scope stack** for locals.
* Names resolve **local → process variable → class → function**; failures produce targeted messages.
* **Overloads** are chosen by cheapest conversion cost; ties and misses are errors.
* Mixed number types get explicit casts at the **common (wider) type**.
* **Poison types** stop one mistake from cascading into dozens of errors.
* The result is the IR, which is the subject of Chapter 9.

---

# Chapter 9: The IR

We just said that the TypeResolver's output is the **IR**. Time to actually look at it, because everything from here on (Desugar, Dce, Ownership, the Emitter) works on it.

## What is an "IR"?

**IR** stands for **intermediate representation**. It's a form of your program that lives *between* the source code and the final output. The compiler's front end translates Gata into the IR; its back end translates the IR into C.

Why not translate the AST straight to C? Think of the AST and the IR as two different kinds of document:

* The **AST** is a faithful record of **what you wrote**. It still has names that are unresolved (`Bump`, which `Bump`?), operators that haven't been checked, shorthand that hasn't been expanded. It's shaped by Gata's *syntax*.
* The **IR** is a record of **what you meant**. Every name is resolved. Every expression has a type attached. Every call points at one specific function by its final C name. It's shaped by the compiler's *needs*.

An analogy: the AST is your handwritten lecture notes, full of abbreviations and arrows. The IR is the typed-up, cleaned-up version where every abbreviation is spelled out, which makes it much easier for someone else to work from.

Having a clean IR also means every later stage can be small. `Dce` (dead code elimination) doesn't need to know how to parse Gata, or what an overload is. It just needs "what does this function call?", and the IR answers that directly.

## Everything has a type

The defining feature of the IR is that **every expression node carries its type**. The base class says so:

```csharp
internal abstract record IrExpr(IrType Type) { ... }
```

Types are themselves a small family of classes (`src/IR/Ir.cs`):

| IR type                     | What it is                                                            |
| --------------------------- | --------------------------------------------------------------------- |
| `IrPrimType`                | a number-ish primitive: `int`, `bool`, `char`, `double`, `usize`, ... |
| `IrClassRef`                | a reference to a class instance (e.g. `Counter`, `String`)            |
| `IrEnumType`, `IrUnionType` | an enum; a tagged union                                               |
| `IrPtrType`                 | a raw pointer `T*`                                                    |
| `IrArrayType`               | a fixed-size array                                                    |
| `IrFuncPtrType`             | a function pointer `func(int) -> int`                                 |
| `IrResultType`              | the result of a `throws` call: "value or error" (Chapter 12)          |
| `IrVoidType`                | no value                                                              |
| `IrErrorType`               | the "poison" type from Chapter 8                                      |

Primitive types are driven by one table, `PrimTypes`: for each spelling, its C name, whether it's an integer or float, its numeric **rank** (used for the "wider type wins" rule), and whether it's unsigned. The comment there says it plainly: "adding a primitive is one line that cannot drift across passes".

### Hash-consing: making types comparable by `==`

A neat trick: IR types are **interned** (the fancy name is *hash-consing*). The first time the compiler sees the type `int*`, it creates the object. Every later `int*` is handed back *that same object*:

```csharp
public static T Intern<T>(T t) where T : IrType => (T)Table.GetOrAdd(t, t);
```

So to ask "are these two types the same?", the compiler can simply compare two references (`from == to`), and it's both fast and obviously correct. You saw this in Chapter 8's `ArgConvCost`: `if (from == to) return 0;`.

## Expressions

Every kind of computed value gets its own node. The main groups:

| Group        | Nodes                                                                                                                                         |
| ------------ | --------------------------------------------------------------------------------------------------------------------------------------------- |
| Literals     | `IrLitInt`, `IrLitFloat`, `IrLitBool`, `IrLitChar`, `IrLitString`, `IrLitNull`                                                                |
| Names        | `IrVar` (a local), `IrGlobal` (e.g. a process variable), `IrSelfExpr`, `IrEnumConst`                                                          |
| Access       | `IrFieldLoad` (`obj.field`), `IrIndex` (`arr[i]`), `IrUnionField`                                                                             |
| Calls        | `IrStaticCall`, `IrInstanceCall`, `IrThrowsCall`, `IrThrowsInstanceCall`, `IrCatchCall`, `IrIndirectCall` (via function pointer), `IrFuncRef` |
| Operators    | `IrBinOp`, `IrUnaryOp`, `IrPostfix`, `IrTernary`, `IrCast`                                                                                    |
| Construction | `IrNew`, `IrNewInit` (a `new` plus items to add), `IrStructLit`, `IrArrayLit`, `IrUnionConstruct`                                             |
| Misc         | `IrInterp` (interpolated string), `IrSizeof`, `IrAddrOf`, `IrDeref`, `IrDefault`                                                              |

Compare `IrInstanceCall` and `IrStaticCall`:

```csharp
internal record IrInstanceCall(IrExpr Recv, string CName, IrType RetType, List<IrExpr> Args) : IrExpr(RetType);
```

An instance call is: a **receiver** (the object, `c`), the **C name** of the function chosen, a **return type**, and **arguments**. Notice there's no method *name* to look up anymore. The overload has been picked; the string `CName` identifies one specific C function. (In Chapter 8 we saw `Mangler` build this name; later in Chapter 10 the Densifier will replace it with a short token. Because *everything* referencing a function holds only this string, renaming is a single sweep.)

## Statements

| Group                   | Nodes                                                                                                |
| ----------------------- | ---------------------------------------------------------------------------------------------------- |
| Declarations/assignment | `IrDeclVar`, `IrAssign`, `IrExprStmt`, `IrAssignValue` (the `assign v;` inside a `catch`)            |
| Control flow            | `IrIf`, `IrWhile`, `IrFor`, `IrForIn`, `IrSwitch`, `IrMatch`, `IrBreak`, `IrContinue`, `IrReturn`    |
| Errors/cleanup          | `IrTryCatch`, `IrThrow`, `IrDefer`                                                                   |
| Blocks                  | `IrBlock`, `IrUnsafeBlock`                                                                           |
| Low-level               | `IrGoto`, `IrLabel` (only created later by the Ownership pass), `IrDebug`, `IrPanic`, `IrNativeStmt` |

You can see here which features are **high-level** (they exist in Gata but not in C): `IrSwitch`, `IrMatch`, `IrForIn`, `IrTryCatch`, `IrDefer`, `IrThrow`, `IrCatchCall`, `IrInterp`. Most of the "lowering" work in the next few chapters is about getting rid of these: replacing each one with a combination of the plain nodes (`IrIf`, `IrWhile`, `IrGoto`, ...). The emitter is only able to write the plain ones, and it will throw an `UnreachableException` if one of the high-level ones sneaks through.

## Containers

At the top, the program is held in an `IrModule`:

```
IrModule
|-- NativeBlocks               # raw C from `native { }` blocks
|-- NativeTypes                # raw C structs from `native type`
|-- Classes                    # each IrClass: fields, methods (IrFunction), operators (IrOperator)
|-- FreeFunctions              # each an IrFunction
|-- Enums, Unions
|-- Processes                  # each IrProcess: IrThreads (each with an entry IrFunction) + state variables
|-- ArrayTypes, FuncPtrTypes   # the distinct array / function-pointer types used
`-- Symbols                    # the symbol table from Chapter 7
```

An `IrFunction` carries its name, its **C name**, return type, parameters, flags (`IsStatic`, `IsEntry`, `IsThrows`, `IsLib`), a **`Visibility`** (which output file it goes to), its body (an `IrBlock`) *or* a raw-C native body (never both), and its annotations.

### Visibility vs. Realm

Remember the two axes from Chapter 5? Here is the visibility side:

```csharp
internal enum Visibility { Shared, Kernel, User }
```

`Kernel` things go into the kernel's C file, `User` things into the userspace C file, `Shared` things are usable from both. `IsLib` marks library code (declared outside any realm), which is emitted as `static inline` so each C file gets its own copy (more in Chapter 13).

## Our example, as IR

Here is what the body of our `Main` looks like after the TypeResolver, written in a shorthand (real nodes also carry spans and types everywhere):

```
IrFunction Main   [entry, Visibility.Kernel]
  IrDeclVar  c : Counter  =
      IrNew("Counter", [])
  IrExprStmt
      IrInstanceCall( recv = IrVar c,
                      cname = "gata_Counter_Bump",
                      ret = void,
                      args = [ IrLitInt 10 ] )
  IrDeclVar  h : int  =
      IrCatchCall(
          call = IrThrowsCall( cname = "gata_Half",
                               inner = int,
                               args = [ IrInstanceCall(recv = IrVar c,
                                                       cname = "gata_Counter_Value",
                                                       ret = int, args = []) ] ),
          handler = IrBlock[ IrAssignValue( IrUnaryOp(neg, IrLitInt 1) ) ],
          inner = int )
  IrExprStmt
      IrStaticCall( cname = "gata_Console_PrintLine",
                    ret = void,
                    args = [ IrInterp([ IrLitString "half=",
                                        IrStaticCall(cname = "gata_Int_ToString",
                                                     ret = String, args = [ IrVar h ]) ]) ] )
```

Compare with the source, and you can see what the TypeResolver did: every call names one specific function; the `throws` call is wrapped in a call-with-handler node; `h`'s type is `int` even though `Half` returns a *result*; and `$"half={h}"` is a single `IrInterp` node holding its parts. But nothing is *lowered* yet. We still have `IrCatchCall` and `IrInterp`, which C can't express. That's the next three chapters.

## Walking the IR: IrWalker and IrRewriter

Almost every later pass needs to "visit every node in the module". Instead of making each pass write its own traversal, Appa provides two shared helpers in `src/Lowering`:

* **`IrWalker`**: visits every node, read-only. Used by passes that gather information (e.g. "which functions does this call?").
* **`IrRewriter`**: visits every node and lets you *replace* them, building a new tree. Used by passes that transform (e.g. the Densifier rewriting every call's `CName`).

A pass overrides only the methods for the nodes it cares about. Look at the Densifier's rewriter, which cares about calls and nothing else:

```csharp
protected override IrExpr RewriteExpr(IrExpr e)
{
    return base.RewriteExpr(e) switch
    {
        IrStaticCall sc   => sc with { CName = Map(sc.CName) },
        IrInstanceCall ic => ic with { CName = Map(ic.CName) },
        ...
        var x => x
    };
}
```

`base.RewriteExpr(e)` does the recursion into children for free. The pass only adds "and if it's a call, change the name". The `with` expression makes a modified copy of a record, which is why IR nodes are `record`s: they're **immutable**, so it's safe for several passes to share nodes without worrying about someone else changing them behind their back.

> [!NOTE]
> There is also a small file called `NodeCoverage.cs`. When a walker or rewriter reaches a node type it has no specific case for, it treats it as "has nothing inside". In debug builds, `NodeCoverage` asserts that this is actually true, and throws if the node does have children. So if someone adds a new node type and forgets to teach the walker about it, a debug build fails loudly instead of a pass silently skipping the node's contents.

## Recap

* The **IR** is a typed, name-resolved version of the program, shaped for the compiler's convenience instead of the programmer's.
* Every expression has a **type**; types are **interned**, so equality is reference equality.
* Calls hold the **final C name** of one specific function, so renaming is a simple sweep.
* Some IR nodes (`IrMatch`, `IrInterp`, `IrCatchCall`, ...) are **high-level** and must be lowered before the emitter can print C.
* `IrWalker` and `IrRewriter` provide traversal so each pass is small.

Next: the passes that simplify, trim and shorten the IR.

---

# Chapter 10: The Cleanup Passes

The TypeResolver gave us the IR. Before memory management and C output, four smaller passes run, each taking the IR in and handing a changed IR out:

```
 IR --> Desugar --> CapabilityScan --> Dce --> Densifier --> (Ownership)
        simplify    what does the      delete  shorten
        syntax      OS need?           unused  names
```

Each of these is short (100-210 lines), does one thing, and is easy to understand on its own. We'll take them in order.

## Pass 1: Desugar

**Syntactic sugar** is a convenience feature that doesn't add any new power. It's a nicer way to write something you could already write. (The name comes from "sweetening" a language.) To **desugar** is to rewrite the nice version back into the plain version.

Appa desugars three things: `switch`, `match`, and interpolated strings. After this pass, the IR contains only the plain `if`/`else` and function calls that C understands.

The pass is an `IrRewriter` (Chapter 9) that overrides just two methods: one for expressions, one for statements.

```csharp
protected override IrExpr RewriteExpr(IrExpr e)
{
    e = base.RewriteExpr(e);              // first rewrite the children
    return e is IrInterp ip ? LowerInterp(ip) : e;
}

protected override IrStmt RewriteStmt(IrStmt s)
{
    s = base.RewriteStmt(s);
    return s switch { IrSwitch sw => LowerSwitch(sw), IrMatch ms => LowerMatch(ms), _ => s };
}
```

"Children first" matters: if an interpolated string sits inside a `switch` case, both should be handled, and doing inside-out guarantees the inner ones are done before the outer one.

### `switch` becomes `if / else if`

Gata's `switch` has no fall-through (no accidental running into the next case). So it's exactly an if/else-if chain over the value:

```gata
switch (x) {
    case 1, 2 { A(); }
    case 3    { B(); }
    default   { C(); }
}
```

becomes, in effect:

```gata
let int __sw0 = x;                   // evaluate the scrutinee once
if (__sw0 == 1 || __sw0 == 2) { A(); }
else if (__sw0 == 3) { B(); }
else { C(); }
```

Notice the temporary `__sw0`. The `x` expression is evaluated **once**, even if it was a function call with side effects. The temp names `__sw{n}` start with two underscores. User variables are not allowed to (that's what `CheckNotReservedLocal` in Chapter 8 protects), so they can never collide.

The loop in `LowerSwitch` builds the chain **backwards**, from the last case to the first, wrapping each `if` around the `else` that was built so far. That's the natural way to build a nested structure.

### `match` becomes tag tests

A `match` works on a **union**, a value that is "one of several shapes". Here is a small one:

```gata
union Shape {
    Circle(double r),
    Rect(double w, double h),
    Point
}
```

(This is the example from the Gata language book.) In C, a union like that becomes a struct with a **tag** (a number saying which variant is active) and a payload (the fields). Chapter 13 shows the exact struct. Matching on it:

```gata
double func Area(Shape s) {
    match (s) {
        case Circle(r)  { return r * r * 3.14159; }
        case Rect(w, h) { return w * h; }
        case Point      { return 0.0; }
    }
}
```

becomes, in effect (variants are numbered in declaration order: Circle 0, Rect 1, Point 2):

```gata
let Shape __mt0 = s;
if (__mt0.__tag == 0)      { let double r = <Circle's r from the payload>; return r * r * 3.14159; }
else if (__mt0.__tag == 1) { let double w = ...; let double h = ...; return w * h; }
else                       { return 0.0; }
```

The bindings (`r`, `w`, `h`) become ordinary local variables read straight out of the payload (an `IrUnionField` node).

Look at the last arm: there's no `if` test on it. That's the trick in `closeLastArm`: if the `match` is **exhaustive** (names every variant, no `default`), then once every other variant is ruled out, the last one *must* be the one. So the last arm is a plain `else`, saving a comparison. (The compiler re-checks the exhaustiveness here instead of trusting that the type checker already did, because this pass can also run on IR from a program that had errors.)

### Interpolated strings become string building

Our `$"half={h}"` has two parts: the text `half=` and the value `h` (already converted to a string by the resolver). The rule in `LowerInterp` depends on how many parts:

* **0 parts**: the empty string.
* **1 part**: just that part.
* **2 parts**: a single string concatenation, `part0 + part1`.
* **3 or more parts**: a `StringBuilder`.

Why the special case? Joining N strings with `+` creates a brand new string at every step: `a+b` allocates, then `(a+b)+c` allocates again and copies the first result... For many parts that's wasteful. A **StringBuilder** keeps one growing buffer:

```
new StringBuilder().Put(a).Put(b).Put(c).ToString()
```

And here is the contract idea from Chapter 7 again. Where does the compiler find `StringBuilder`, `Put`, and `ToString`? Not hardcoded names: `sym.Builtins[BuiltinTypes.StringBuilder]`, whichever class libgata marked `@builtin(StringBuilder)`. If the library has no such class, the pass falls back to `+`.

> [!NOTE]
> The pass is called **Desugar** but, as you can see, it is also a **lowering** pass: "lowering" means rewriting a high-level construct into lower-level ones. We use both words. A good way to remember: *sugar* is about convenience for the programmer; *lowering* is about getting closer to what the machine (or C) can express.

## Pass 2: CapabilityScan

This pass is where Appa's whole-program nature starts to pay off in a way that's unusual for a compiler.

### The idea

A GatOS kernel has many subsystems: a memory allocator, a keyboard driver, a timer, a scheduler for multitasking, a framebuffer terminal... If your program is "print 'hello' and halt", you don't need a heap, a scheduler, or a keyboard driver. Including them wastes space and slows boot.

Because Appa sees the *entire* program, it can **prove** what the program does and doesn't need. This pass works that out. The README gives a real measurement: a minimal serial program yields a kernel of around **66 KB**, versus around **218 KB** for a full-featured framebuffer one.

### How it works

It's a graph traversal. Start at the entry points (the kernel's `entry func`, process thread entries, process state initializers, and any `_deinit` methods, because destructors run whenever a reference count hits zero, so nobody "calls" them). Then follow every call to find every reachable function body, and note what the code touches:

```csharp
protected override void WalkExpr(IrExpr e)
{
    switch (e)
    {
        case IrNew: Mem = true; break;                      // allocating objects needs a heap
        case IrNewInit ni: Mem = true; Call(ni.AddCName); break;
        case IrStaticCall sc: Call(sc.CName); break;        // follow the call
        case IrInstanceCall ic: Call(ic.CName); break;
        ...
    }
    base.WalkExpr(e);
}

private void Call(string cname)
{
    if (cname == m.Symbols.FloorName(Roles.EnvRead) ||
        cname == m.Symbols.FloorName(Roles.EnvKeyRead) ||
        cname == m.Symbols.FloorName(Roles.EnvKeyPending)) Input = true;
    if (cname == m.Symbols.FloorName(Roles.EnvAlloc)) Mem = true;
    if (cname == m.Symbols.FloorName(Roles.EnvTime)) Time = true;
    if (_funcs.TryGetValue(cname, out var f)) Enter(cname, f.Body);   // keep walking into callee
    ...
}
```

Four flags come out:

| Flag      | Set when the reachable code...                   |
| --------- | ------------------------------------------------ |
| `Mem`     | uses `new`, or calls the environment's allocator |
| `Input`   | calls the environment's input or key functions   |
| `Time`    | calls the environment's clock                    |
| `Threads` | the program declares any `process`               |

In our example, `new Counter()` sets `Mem`; nothing reads input or time; no processes. Notice again the `FloorName(Roles.EnvRead)` pattern: the scan doesn't know any real C name, only roles (Chapter 7).

### From flags to compiler switches

Later, `Toolchain.ResolveCaps` (Chapter 14) combines these flags with the project's `.gconf` settings and turns them into `-D` flags for GCC: `-DGATA_CAP_MEM`, `-DGATA_CAP_INPUT`, `-DGATA_CAP_THREADS`, `-DGATA_CAP_TIME`. GatOS's C source is full of `#ifdef GATA_CAP_MEM ... #endif` blocks, so the unneeded parts of the kernel simply aren't compiled. The capabilities also imply each other (threads need a heap and input; the clock needs interrupts, which need memory mappings) and those rules are written down in one place, covered in Chapter 14.

If you set `CapabilityDiscovery` to `Off` in the manifest, the scan's findings are ignored and everything is assumed to be needed.

## Pass 3: Dce (dead code elimination)

**Dead code** is code that can never run, or whose results are never used. **Dead code elimination (DCE)** is deleting it. Real programs accumulate a lot of it, especially when you `import` a whole library to use one function from it.

Appa does it at the granularity of **units**:

* A **free function** is one unit.
* A **whole class** is one unit. (If any method of a class is reachable, the whole class stays. Splitting classes apart would complicate struct layouts and ARC destructors.)

### Starting points ("roots")

The algorithm: mark things as **live**, starting from roots, and follow references. Whatever is never marked is deleted. The roots are:

* All `entry func`s,
* Each process's state initializer and thread entry functions,
* The ARC runtime functions (`alloc`, `retain`, `release`, `obj_init`), because the **Ownership** pass is about to invent calls to them that don't exist in the IR yet,
* Anything marked `@keep`: an escape hatch for things that only native C code references, which DCE can't see,
* The field types of every union (unions are emitted whole and never pruned).

Then it's the same worklist loop as the Monomorphizer and the capability scan: pop a live unit, scan everything inside it, mark what it references, repeat until the queue is empty.

```csharp
while (_work.Count > 0)
    ScanUnit(_work.Dequeue());

return m with
{
    Classes       = [.. m.Classes.Where(c => _live.Contains(new UnitKey(c.Name, false)))],
    FreeFunctions = [.. m.FreeFunctions.Where(f => f.IsEntry || _live.Contains(new UnitKey(f.CName, true)))],
    ArrayTypes    = [.. m.ArrayTypes.Where(a => _liveComposites.Contains(a.MangledName))],
    FuncPtrTypes  = [.. m.FuncPtrTypes.Where(f => _liveComposites.Contains(f.MangledName))],
};
```

The result is a new module with only the live classes, functions, and the array/function-pointer types still used by something live.

### Why this order?

DCE runs *after* CapabilityScan and *before* the Densifier. Capability scan looks at the same reachability and is independent, so order between those two doesn't matter much. But DCE must come before renaming: there's no point inventing short names for a hundred functions you're about to delete.

## Pass 4: Densifier

After DCE, the module holds only what's needed. The **Densifier** gives it short names.

### Why shorten names?

The names we've been producing are long and readable: `gata_Counter_Bump`, `gata_Half`. In a kernel image, symbol names make binaries bigger, and long names add noise. Densifying replaces them with compact, sequential tokens in base 36:

```
__g0, __g1, __g2, ..., __g9, __ga, __gb, ..., __gz, __g10, __g11, ...
```

```csharp
private string Next()
{
    string t;
    do { t = "__g" + Base36(_seq++); }
    while (_taken != null && _taken.Contains(t));      // skip any name the program already uses
    return t;
}
```

Base 36 uses digits `0-9` and letters `a-z`, so it's compact. And it's careful: `_taken` holds names that already mean something (e.g. an `@extern` function that happens to be named `__g5`) so a token never collides with one.

### What keeps its name?

Not everything can be renamed. Some names are part of an interface that something *outside* the compiler relies on. `Run()` first builds the `_taken` set of names that must survive:

* `@extern` functions (the linker needs the real name),
* `entry func`s (the boot code calls them by a fixed name),
* `@keep` functions and classes (native C text mentions them by name),
* enums, unions, native types (their names/members are referenced from native C),
* process state variables and initializers.

Everything else, which is internal methods, operators, plain free functions, and ordinary classes, gets a dense token.

### How the renaming is done

Because every call in the IR holds just a `CName` string (Chapter 9), renaming is a mechanical sweep:

1. Build the map `oldName -> denseToken`.
2. Use an `IrRewriter` (`CallRenamer`) to rewrite every `IrStaticCall`, `IrInstanceCall`, `IrThrowsCall`, `IrFuncRef`, etc. to the new name.
3. Rewrite each function's and class's own `CName`.
4. Also update the intrinsic table, so `retain` is now looked up under its new name (`intrinsics[role] = d`).
5. Tell `Mangler` about the new class names (`Mangler.SetDense(classTok)`), since later stages ask it for class type names.

### The sourcemap

Of course `__g7` is not helpful when debugging. So the pass also returns a **sourcemap**: a dictionary from each dense token back to its readable name (`__g7 → Counter.Bump`). With `--emit-sourcemap` Appa writes it to a `sourcemap.json` file next to your output, so when GCC or a debugger mentions `__g7` you can look up what it was.

> [!CAUTION]
> The order **Dce → Densifier → Ownership** is fixed, and Ownership is the reason. Ownership (next chapter) *invents* calls to the `retain` and `release` functions that were never in the IR. If it ran *before* the Densifier, those invented calls would use old names and the rename sweep would have to find and fix them. Running Ownership *after* means it simply asks the (already updated) intrinsic table for the new names.

## What our example looks like now

After these four passes, using readable names (to keep it legible; the real output has tokens like `__g7`):

```
Main (entry):
    Counter c = new Counter();
    Counter.Bump(c, 10);
    ... Half(Counter.Value(c)) catch { assign -1 } ...
    Console.PrintLine( "half=" + h_as_string );          <- was an IrInterp; two parts, so '+'

Dropped by DCE:  everything in libgata that nothing here reaches
Capabilities:    Mem  (because of 'new')
```

Still to come: the `catch`, and the memory management of `c`.

## Recap

* **Desugar** rewrites `switch`, `match` and interpolated strings into plain `if`/`else`/calls.
* **CapabilityScan** works out which OS features the program needs by following the call graph, so the kernel can leave out the rest.
* **Dce** deletes functions and classes that can't be reached from an entry point.
* **Densifier** replaces readable names with compact base-36 tokens, except for names that must stay stable, and records a **sourcemap**.
* The order of the passes is deliberate; each one makes the next one's job smaller.

Now we reach the hardest and most interesting pass: **Ownership**, which makes `new Counter()` safe.

---

# Chapter 11: Memory Management and the Ownership Pass

Our example program says `new Counter()`. That asks the computer for a chunk of memory. But who gives it back? If nobody does, a long-running program (like an operating system) eventually runs out of memory. If someone gives it back **too early**, and the program uses it afterwards, you get a crash or corrupted data, one of the nastiest classes of bug there is.

Managing this correctly is the single hardest thing a language runtime does, and it's what the biggest, most intricate lowering pass in Appa (`Ownership.cs`, about 1,200 lines) is for.

## Three ways to manage memory

1. **Manual** (C): you call `malloc` and `free` yourself. Fast and simple, but it's *very* easy to forget a `free` (leak), free twice (crash), or use something after freeing it.
2. **Garbage collection** (Java, Go, Python): a runtime component periodically scans memory to find what's no longer used. Convenient, but it needs a sizable runtime, can pause your program, and is hard to run inside a kernel.
3. **Reference counting** (Swift, Objective-C; Python does it too): every object keeps a **count** of how many things currently point at it. When the count hits zero, nobody can reach it, and it's freed on the spot.

Gata uses the third, and calls it **ARC**, *automatic reference counting*, where "automatic" means *you* don't write the counting; the compiler does. That's the job of the Ownership pass.

An analogy: think of a lit room in a shared office. Everyone who walks in **retains** the room (+1 person inside). Everyone who leaves **releases** it (-1). When the last person leaves and the count reaches zero, the lights go off. Nobody has to appoint a "light-switch person"; the rule alone makes it correct, as long as everyone follows it every single time.

The compiler's job is to be the world's most reliable office worker: insert every "walk in" and "walk out" so that none is forgotten.

## The runtime half: what a counted object is

Every class instance carries a small header as its first field. You saw its definition in `libgata/Runtime.g` (Chapter 7):

```gata
@intrinsic(obj_header)
native type obj {
    gata_Fn_void__void_p __dtor;   // every class's destructor. NULL if it has none
    size_t                __rc;    // strong reference count (GATA_RC_STATIC marks a static object)
}
```

and three tiny functions that the compiler calls but doesn't define:

* **`obj_init(o, dtor)`**: sets the count to 1 (the creator owns the first reference) and stores the destructor.
* **`retain(p)`**: count + 1.
* **`release(p)`**: count - 1; **if it reached 0**, call the destructor (which releases the object's own fields), then free the memory.

String literals use a trick: their count is a special sentinel value (`GATA_RC_STATIC`), and `retain`/`release` leave objects with that value untouched. So `"hello"` can live in the program's read-only data and never be freed.

When the program has any `process`es (threads), the counting uses atomic CPU instructions (safe across threads); with a single thread it uses plain, faster increments. This switch is `GATA_RC_ATOMIC`, which the emitter and toolchain define based on whether processes exist.

> [!NOTE]
> Everything above lives in **libgata**, written in Gata with a little C. The compiler only knows the *roles* (`retain`, `release`, ...). This chapter is about the **compiler half**: deciding *where* to call them.

## What's "managed"?

Not everything is reference counted. `ManagedTypes` (a 70-line helper) answers the question:

* Every **class instance** is managed, except `module`s (stateless bags of functions, never instantiated). That includes `String`.
* A **union** is managed if any of its variants holds a managed value (and if a union holds a managed union, it's managed too; that's the small worklist in the constructor).
* **Primitives**, **raw pointers**, and **fixed arrays** are not managed. The code comment is explicit that arrays are "raw storage the author counts by hand".

So `int h` is untouched. `Counter c` gets counted.

## The core idea: ownership

Here's the mental model that makes the rest of the pass make sense. Every reference-counted value that a variable holds is **owned**: the variable holds exactly one of the counts (a "+1"). When that variable goes out of scope, it must give its +1 back.

The Ownership pass classifies every expression:

* A **producer** gives you a fresh +1 that nobody else owns. `new Counter()` is a producer. So is a string literal, and so is any call returning a managed value (the function's return convention is "I hand you a +1").
* A **borrowed** value is just a reference you look at, owned by someone else, a variable, a field. If you want to *keep* it, you must retain it (get your own +1).

From that, the rules are almost mechanical:

| Situation                                   | What the pass emits                                                                             |
| ------------------------------------------- | ----------------------------------------------------------------------------------------------- |
| `let Counter c = new Counter();`            | Nothing extra. The producer's +1 becomes `c`'s +1. Remember `c` as an **owner** in this scope.  |
| `let Counter d = c;`                        | `c` is borrowed, not a producer. **Retain** it: `d = retain(c)`. Now both own a count.          |
| Scope ends                                  | **Release** every owner declared in it, **in reverse order**.                                   |
| `c = something;`                            | Evaluate the new value (+1) into a temp, **release the old** value of `c`, then store the temp. |
| `return c;`                                 | Retain (since `c` is borrowed), stash in a temp, release the scope's owners, return the temp.   |
| `Bump(c, 10)`                               | Passing `c` as an argument: it's only borrowed for the call. No retain, no release.             |
| A producer used as an argument or discarded | Hoist into a temp, use it, release it at the end of the statement.                              |

Let's see a few of these as real code.

## Walkthrough 1: the lifetime of `c`

Our `Main`, ignoring the `throws` part for now:

```gata
let Counter c = new Counter();
c.Bump(10);
...
}   // end of the block
```

becomes (in readable C-ish form):

```c
Counter* c = new_Counter();       // new returns a +1; c owns it
Counter_Bump(c, 10);              // borrowed: no counting
...
release(c);                       // end of scope: give the +1 back → count 0 → destructor → free
```

Behind `new_Counter()`: allocate, set the header (count 1), run `_init`. After `release(c)`: count goes 1 → 0, `__dtor` is called (releasing any managed *fields* the object holds), and then the memory is freed. The programmer wrote none of this.

## Walkthrough 2: assignment (and why a temp)

```gata
c = new Counter();         // c already owns one
```

The pass lowers this in `LowerAssign`:

```c
Counter* __asg1 = new_Counter();     // the new value, +1
release(c);                          // drop the old one
c = __asg1;                          // install the new one
```

Why the temporary? Consider `c = c;` (or `a = a.next`, an assignment where the new value *depends on the old*). If we released the old value first and the new value was reached *through* it, we'd free the very thing we were about to store. By evaluating the new value first, into a temp, the order is safe. The pass's comment about this: *"through a temp so that self-assignment does not free the value being stored"*.

## Walkthrough 3: return

```gata
Counter func Make() {
    let Counter c = new Counter();
    return c;
}
```

`c` is a borrowed variable and we're returning it out of the function, but `c` itself is about to be released at the end of the scope. So the pass must give the caller their own count:

```c
Counter* Make(void) {
    Counter* c = new_Counter();       // +1 (c's)
    Counter* __ret0 = retain(c);      // +1 (the caller's), count is now 2
    release(c);                       // c goes out of scope, count is now 1
    return __ret0;                    // the caller owns the remaining +1
}
```

The order matters. `LowerReturn` evaluates the return value (consuming a +1), *then* releases all owners, *then* returns. Doing it any other way risks freeing the object before returning it. (If the returned expression had been a producer like `return new Counter();`, there'd be no retain and no `c` to release: the +1 simply flows straight out.)

## Temporaries in the middle of expressions

Reference counting gets tricky with expressions that create values you never name:

```gata
Console.PrintLine(MakeGreeting().ToUpper());
```

`MakeGreeting()` returns a fresh `String` (+1). Nobody holds it in a variable. After `ToUpper()` runs, who releases it? The Ownership pass makes the invisible visible: it **flattens** the expression, hoisting each producer into a named temp, and releases the temp when the whole statement is done:

```c
String* __a0 = MakeGreeting();        // +1, hoisted
String* __a1 = ToUpper(__a0);         // +1, hoisted
PrintLine(__a1);
release(__a0);                         // end of statement
release(__a1);
```

Two helper lists in the source do this bookkeeping: `_pre` collects the hoisted statements "to run before", and `_cl` ("cleanup") collects the temps "to release after". Each lowering routine notes the list lengths on entry and drains back to them on exit, a neat way to make the bookkeeping nest correctly.

`Flatten` and `Consume` are the two workhorse functions:

```csharp
private IrExpr Consume(IrExpr e)
{
    IrExpr s = Flatten(e, true);
    return IsManaged(e.Type) && !IsProducer(e) && !_inUnsafe ? Retain(s) : s;
}
```

"`Consume`: produce a value that the caller will own (+1). If the expression already produces a +1, great; if it's merely borrowed, retain it." `Flatten(e, owned: false)` means "I only need to look at this; hoist producers into temps that get released later."

## Leaving a scope early: break, continue, return, throw

The end of a block isn't the only way out. A `return` in the middle, a `break`, a `continue`, or a `throw` all leave scopes early, and each must release the owners of **every scope being exited**, but *not* the scopes it stays inside.

That's what the `Frame` stack is for. A **frame** represents one lexical scope and holds:

```csharp
private sealed class Frame
{
    public List<(string Name, IrType Type)>? Owners;   // variables to release on exit
    public List<IrStmt>? Defers;                       // deferred actions (Chapter 12)
    public bool Loop;                                  // is this a loop body?
    public bool Try;                                   // is this a try block?
}
```

* `return` releases frames all the way out (`ReleaseForExit(outs, _ => false)`; it never stops).
* `break` and `continue` release frames only up to the nearest **loop** frame (`f => f.Loop`).
* A `throw` inside a `try` releases up to the nearest **try** frame (`f => f.Try`).

The same `ReleaseFrame` function does the work at normal exit and early exit, so there's one place to get right.

## `unsafe`: stepping outside the rules

Sometimes you need to manage lifetimes by hand, for example, `List[T]`'s own implementation, which holds a raw array of elements and calls `release(self.data[i])` itself (in the `_deinit` of `libgata/List.g`). Gata offers `unsafe { }` blocks for that. Inside one, the Ownership pass **stops**: no owner tracking, no consume-retains, no hoisting (`_inUnsafe`). You take over, and the compiler trusts you. When control leaves the block via `return`/`break`, the *enclosing* safe frames still get released.

## Memory cycles

Reference counting has one famous weakness: **cycles**. If A holds a reference to B and B holds a reference to A, both counts stay at least 1 forever even when nothing else can reach them. Nobody ever frees them.

Appa can't fix that (no garbage collector), but it detects likely cycles at compile time: `WarnReferenceCycles` in the pipeline runs **Tarjan's algorithm** (a classic algorithm for finding groups of mutually-reachable nodes, called strongly connected components) over the "class A has a field of class B" graph and emits warning `G101` for each cycle it finds. It's a warning, not an error: some cycles are intentional or broken by hand.

## Where this sits in the pipeline

Why is ARC a separate IR-to-IR pass instead of something the C emitter does while printing? A note in `Flatten`'s comment says it "mirrors the emitter's former EmitExprH", in an earlier version, this logic *was* in the emitter. The source doesn't spell out why it moved, but the benefits are easy to see:

* The emitter is dumb and simple: print each node.
* The ARC logic is testable on its own, looking at the IR before and after.
* It runs **after the Densifier**, so the calls it creates use already-final names (Chapter 10).

## Recap

* Gata uses **ARC**: each object has a count, and the compiler inserts `retain`/`release`.
* A **producer** hands you a +1; **borrowed** values need a retain if you keep them.
* Variables **own** their value; leaving a scope releases owners in reverse order.
* Assignment, return, temporaries, and early exits each have a lowering recipe, all built on a stack of **frames**.
* `unsafe` turns the machinery off; cycles are detected as warnings.

The same pass also handles the other thing C doesn't have: errors. That's next.

---

# Chapter 12: Errors, `throws`, `try`/`catch` and `defer`

C has no exceptions. A C function that can fail usually signals failure through its return value (`-1`, `NULL`) and a global like `errno`, and the caller has to remember to check. Forget, and the error silently becomes a wrong answer.

Gata gives you a proper language feature for failure, and Appa's job is to lower it into plain C. This is handled by the same Ownership pass as Chapter 11, which is no accident: **failure is just another way of leaving a scope early**, and leaving scopes early is exactly what the frame machinery already handles.

## The Gata side

Our example has all three pieces:

```gata
throws int func Half(int x) {
    if (x % 2 != 0) { throw; }          // fail
    return x / 2;                        // succeed
}

...
let int h = Half(c.Value()) catch { assign -1; };    // handle failure on the spot
```

The rules:

* A function marked **`throws`** may fail. `throw;` is how it fails. Note there's no error *value* attached: a failure is just "it didn't work".
* A caller **must** deal with that: either **`catch`** it right at the call (`... catch { ... }`, where `assign v;` supplies a replacement value), or wrap statements in **`try { ... } catch { ... }`**, or be a `throws` function itself so the failure passes up to *its* caller.
* The type checker (Chapter 8) enforces this. A `throws` call that isn't handled is a compile error, which is the whole point.

## Lowering strategy: return a struct

Since C functions return one value, Appa makes a `throws` function return a **struct** that holds the value *and* a flag:

```c
typedef struct { int32_t value; bool has_error; } Result_int;
```

(There's one for each distinct inner type: `Result_int`, `Result_Counter`, ... A `throws` function with no return value uses `int` as its inner type; `void` folds to `int`. The typedefs are written by `Emitter.EmitResultTypedefs`.)

In the IR, this is `IrResultType`: when you saw the type of `IrThrowsCall` in Chapter 9, its type is `Result(InnerType)`. The Ownership pass then makes the two sides of the contract concrete.

### The callee: `Half`

```gata
throws int func Half(int x) {
    if (x % 2 != 0) { throw; }
    return x / 2;
}
```

- `throw;` becomes "release everything owned, then return an error Result".
- `return v;` becomes "return a success Result containing `v`".

In sketch form (we'll use `Result_int` for the type):

```c
Result_int Half(int x) {
    if ((x % 2) != 0) {
        return (Result_int){ .has_error = true };           // value omitted: C zero-fills it
    }
    int __ret0 = (x / 2);
    return (Result_int){ .value = __ret0, .has_error = false };
}
```

In the source these are `ErrorResult()` and `OkResult(...)`, built as `IrStructLit` nodes. A `throws` function that falls off its end without an explicit `return` gets an ok-result `return` added automatically (`LowerFunction`).

### The caller: three shapes

How the call site is lowered depends on how the failure is handled.

#### Shape 1: propagate (no handler, no `try`)

```gata
throws int func Quarter(int x) {
    let int h = Half(x);        // no catch: failure passes up
    let int q = Half(h);
    return q;
}
```

The first line becomes:

```c
Result_int __res_h = Half(x);
if (__res_h.has_error) {
    /* release this function's owners */
    return (Result_int){ .has_error = true };       // pass the failure to *our* caller
}
int h = __res_h.value;
```

That block is `ThrowsCheck`, and look at what it is: "if the call failed, do what `throw;` does". Failure propagates one level at a time up the call stack, with each function releasing its own owners on the way. It's roughly the manual error-checking convention in C, written for you and never forgotten.

#### Shape 2: inline `catch` (our example)

```gata
let int h = Half(c.Value()) catch { assign -1; };
```

`LowerCatchDecl` turns this into a bare declaration followed by an if/else on the Result:

```c
int h;                                          // declared first, so both arms store into it
Result_int __res_h = Half(Counter_Value(c));
if (__res_h.has_error) {
    h = -1;                                     // the handler body; 'assign -1' became a store
} else {
    h = __res_h.value;                          // success: take the value
}
```

The source comment explains why the variable is declared first: it keeps `h` owned by the *enclosing* block, "the whole point, since a try would trap it". (Declaring it inside a branch would end its lifetime too early.) For managed values (like `let Counter got = MaybeCounter(t) catch { assign new Counter(); };`) the declaration starts as `NULL`, so the failure path never releases garbage, and `assign` consumes a +1 into the variable just as the success branch's call already did.

The handler is lowered in its own frame, so anything it declares gets released at the end of the handler.

#### Shape 3: `try { } catch { }`

```gata
try {
    let Counter q = MaybeCounter(u);
    caught += q.Value();
}
catch { caught += 1; }
```

This one needs a *jump*, because a failure can happen anywhere in the middle of the `try` block and execution has to leave that block and land in the handler. C has `goto` for exactly this. The pass emits two labels, numbered per `try` (`tc.Seq`):

```c
{
    bool __has_error = false;
    Result_Counter __res_q = MaybeCounter(u);
    __has_error = __res_q.has_error;
    if (__has_error) {
        /* release owners inside the try */
        goto __catch_3;
    }
    Counter* q = __res_q.value;
    caught += Counter_Value(q);
    release(q);
    if (__has_error) goto __catch_3;
}
goto __end_3;
__catch_3:;
{
    caught += 1;
}
__end_3:;
```

This is `LowerTryCatch`. The structure is:

1. A flag `__has_error`, declared at the top of each `try`.
2. Every throwing call inside sets the flag, and if set, **releases only the scopes inside the try** (`ReleaseForExit(branch, f => f.Try)`) and jumps to `__catch_N`.
3. If the try block completes normally, jump over the handler to `__end_N`.

Notice what `goto` is doing here that you were told never to do in school: it's perfectly appropriate as a *compiler output* for structured error handling. Programmers don't write it; the compiler writes it, in a rigidly consistent pattern.

> [!NOTE]
> The `try` frame is the reason the `Frame` class has a `Try` flag (Chapter 11). A failure in the `try` releases frames *out to the try boundary*, whereas an uncaught failure in a function releases frames all the way out. Same machinery, different stopping point.

## Why throwing calls can't nest

Look back at Chapter 8: `ForbidNestedThrows` rejects something like `f(g())` when both throw. Now the reason is clear. The lowering gives each throwing call its own temp `__res_*` and a check right after it. A throwing call buried inside another expression has nowhere for that check to go, since the outer expression would be evaluated with a half-computed argument. So Gata's rule is simple: **a throwing call must be the whole right-hand side of a `let`, an assignment, or a statement.** If you want to combine them, bind the inner one to a variable first.

## `defer`: run this when I leave

The last feature in this family. `defer` schedules an action to run when the current scope exits, however it exits:

```gata
int func DeferAndReturn(int k) {
    let Counter c = new Counter();
    c.Bump(k);
    defer { let Counter shadow = new Counter(); shadow.Bump(1); }
    if (k % 2 == 0) { return c.Value(); }
    return 0;
}
```

(That's lightly adapted from the Boot fixture, whose comment notes it was "the shape that used to fault the compiler outright, and whose deferred action must still run exactly once per exit".)

There are *two* exits from this function (two `return`s), and the deferred block must run on both. The implementation reuses the frame machinery from Chapter 11. `LowerDefer` doesn't emit anything at the `defer` statement; it just **registers the action in the current frame**:

```csharp
public void AddDefer(IrStmt action)
{
    Defers ??= [];
    Defers.Insert(0, action);     // insert at the front: last deferred runs first
}
```

Then, wherever a frame is released (normal end of scope, or any early exit), `ReleaseFrame` first splices the deferred actions in, then releases the owning locals:

```csharp
private void ReleaseFrame(Frame f, List<IrStmt> outs)
{
    if (f.Defers != null)
        foreach (var action in f.Defers) LowerStmt(action, outs);     // run defers first (last-in, first-out)
    if (f.Owners != null)
        for (int i = f.Owners.Count - 1; i >= 0; i--)
            outs.Add(ReleaseStmt(new IrVar(f.Owners[i].Name, f.Owners[i].Type)));   // then release locals, reverse order
}
```

Two details worth noting:

* **Order:** defers first, locals second. A deferred action can therefore still *use* a local variable before ARC touches its count. The comment says so: *"that order so a defer can still use a local before ARC touches its refcount."*
* **The action is copied at every exit.** The deferred block is re-lowered at each splice site (`LowerStmt(action, outs)` runs again each time), so each copy gets its own fresh temp names. Our function above ends up with the shadow block's code appearing twice in the C output: once before each `return`.

This is exactly how C++ destructors and Go's `defer` are conceptually implemented: not with magic at run time, but by copying the cleanup code to every place the scope can be left.

## Putting it together for `Main`

Let's combine this chapter and the last for our example's `Main`, in readable sketch form after the Ownership pass:

```c
void Main(void) {
    Counter* c = new_Counter();                       // +1, c owns it
    Counter_Bump(c, 10);

    int h;
    Result_int __res_h = Half(Counter_Value(c));
    if (__res_h.has_error) { h = -1; }
    else                   { h = __res_h.value; }

    String* __a0 = GATA_STRLIT(String, "half=");      // the literal: a producer, hoisted
    String* __a1 = Int_ToString(h);                   // h as a string
    String* __a2 = String_add(__a0, __a1);            // the Desugar'd interpolation: one '+'
    Console_PrintLine(__a2);
    release(__a0);                                     // end of statement: release the temps
    release(__a1);
    release(__a2);

    release(c);                                        // end of scope: release the owner
}
```

(The string `"half="` is a static literal with the sentinel count, so retain/release on it do nothing; the concatenated result is a fresh string that must be released.)

That is the whole front end. From here, the program is simple enough that printing C is nearly mechanical.

## Recap

* A `throws` function returns a **`Result_T` struct**: `{ T value; bool has_error; }`.
* `throw;` returns an error Result (after releasing owners); `return v;` returns an ok Result.
* A call site is lowered one of three ways: **propagate** (check, and return an error Result), **inline `catch`** (if/else on the Result), or **`try`/`catch`** (flag + `goto` to labels `__catch_N`/`__end_N`).
* Throwing calls can't be nested inside other expressions, because each needs its own check.
* **`defer`** actions are registered on the current frame and copied into every exit path, before the locals are released.

Now we have an IR that C can express. Time to write C.

---

# Chapter 13: Emitting C

We have arrived at the back end. The IR is now "flat": no `match`, no `throws`, no `defer`, no interpolation. Every memory operation is an explicit call. Every name is final. All that's left is to *print it as C*.

This is the job of two classes: the **Emitter** (`Emitter.cs`, 1,600 lines) turns the IR into C text; the **Layout** (`Layout.cs`, 176 lines) arranges that text into files.

## The Emitter's philosophy: be boring

By design, the Emitter makes **no decisions**. Every difficult question, which overload? does this need a retain? what happens on failure?, was answered earlier and recorded in the IR. The Emitter's job is a mechanical translation, one IR node to one piece of C. You can see this in its statement dispatcher:

```csharp
private void EmitStmt(IrStmt s, CodeWriter w)
{
    switch (s)
    {
        case IrGoto g:       w.Line($"goto {g.Label};"); break;
        case IrLabel l:      w.Line($"{l.Name}:;"); break;
        case IrBlock b:      EmitBlock(b, w); break;
        case IrDeclVar dv:   EmitDeclVar(dv, w); break;
        case IrReturn rs:    ... "return " + expr + ";" ...
        case IrBreak:        w.Line("break;"); break;
        case IrIf ifs:       EmitIf(ifs, w); break;
        case IrWhile ws:     ...
        case IrFor fr:       EmitFor(fr, w); break;
        default: throw new UnreachableException($"[Emitter] unhandled IrStmt: {s.GetType().Name}");
    }
}
```

Look at the `default`. Remember Chapter 9: high-level nodes like `IrMatch` must have been lowered by now. If one slipped through, the Emitter crashes with a clear message instead of guessing. That's a deliberate "fail loudly" check that the earlier passes did their job.

## Output buffers: ten `CodeWriter`s

A `CodeWriter` is a small helper that accumulates lines of text with automatic indentation (`Line`, `Block`, `Braces`). The Emitter creates **ten** of them:

```csharp
private readonly CodeWriter _sharedH = new();
private readonly CodeWriter _kPre = new(), _kTypes = new(), _kFwd = new(), _kFuncs = new(), _kBoot = new();
private readonly CodeWriter _uPre = new(), _uTypes = new(), _uFwd = new(), _uFunc = new();
```

Why so many? Because the output isn't a single file. Recall from Chapter 5 that code lives in a **realm**, and that kernel code and userspace code are kept apart: they are compiled as separate C files, with somewhat different compiler flags (Chapter 14 shows that the generated userspace file is deliberately excluded from some kernel-only flags). So there are two **translation units** (a "translation unit" is simply one `.c` file as the C compiler sees it), plus one shared header:

| Buffers                                          | End up in                  | Contents                                                                  |
| ------------------------------------------------ | -------------------------- | ------------------------------------------------------------------------- |
| `_sharedH`                                       | `shared.h`                 | Types used by both sides                                                  |
| `_kPre`, `_kTypes`, `_kFwd`, `_kFuncs`, `_kBoot` | `kmain.c`                  | Kernel: preamble, types, forward declarations, function bodies, boot code |
| `_uPre`, `_uTypes`, `_uFwd`, `_uFunc`            | `uproc.c` (or `program.c`) | Userspace: same pieces                                                    |

And within each unit, the pieces are separate buffers because **C is order-sensitive**. C needs a type declared before it's used, and a function declared (or fully defined) before it's called. By keeping *preamble*, *types*, *forward declarations* and *function bodies* in separate buffers, the Emitter can write things in whatever order is convenient and still glue them together in the order C needs.

## `Build()`: what gets emitted, in order

```csharp
public EmitOutput Build()
{
    EmitRefCountMode();         // #define GATA_RC_ATOMIC 0 or 1
    EmitForwardTypedefs();      // typedef struct gata_Counter gata_Counter;
    EmitEnums();
    EmitAggregateTypes();       // arrays, function pointers, unions (in dependency order)
    EmitIntrinsicProtos();
    EmitUnionArc();             // retain/release for unions holding managed values
    EmitUnionEq();
    EmitResultTypedefs();       // Result_int, ...

    foreach (var nb in module.NativeBlocks) EmitNativeBlock(nb);
    foreach (var nt in module.NativeTypes) EmitNativeType(nt);
    foreach (var cls in module.Classes) EmitClass(cls);
    foreach (var fn in module.FreeFunctions) EmitFreeFunc(fn);
    foreach (var proc in module.Processes) { EmitProcessState(proc); foreach (var t in proc.Threads) EmitThread(t, proc); }
    ...
}
```

Let's visit the interesting ones.

### Forward typedefs

A class can have a field that points to another class, and they might point at each other. In C that's solved with a **forward declaration**: `typedef struct gata_Counter gata_Counter;` announces "a struct by this name exists; I'll define it later". All of these are emitted first, in the shared header, so anything can mention any class pointer before the full struct is known.

### Types that depend on other types

Unions, fixed arrays, and function-pointer types can contain each other (a union whose variant holds an array of function pointers...). C requires the inner type to be fully defined first. `EmitAggregateTypes` does a **depth-first walk**: to emit a type, first emit its dependencies, then it. A union looks like this in C (using the `Shape` union from Chapter 10):

```c
typedef struct {
    int __tag;                       // which variant is active: 0 = Circle, 1 = Rect, 2 = Point
    union {
        struct { double r; } Circle;
        struct { double w; double h; } Rect;
    } payload;                       // variants with no fields (Point) need no entry
} gata_Shape;
```

That is exactly the `__tag` and `payload.Circle.r` that the Desugar pass's `match` lowering refers to (Chapter 10). For unions that hold managed values, the Emitter also generates `retain`/`release` functions that `switch` on the tag to count the right field (`EmitUnionArc`), and a generated equality function.

### Result types

Chapter 12's `Result_T` structs: for each distinct `throws` return type, `typedef struct { T value; bool has_error; } Result_T;`.

### Classes

A class turns into a C `struct`, plus functions. For our `Counter`:

```c
struct gata_Counter {
    <obj_header> __gata_obj;      /* arc header */
    int32_t n;                    /* field */
};
```

The **object header is always the first member**. That's what lets `retain`/`release` treat any class pointer as a pointer to a header (the aliasing trick noted in `Runtime.g`). The header type's name isn't hardcoded: it comes from whatever libgata tagged `@intrinsic(obj_header)`.

The class also gets:

**An allocator**, the function behind `new Counter()`:

```c
static inline gata_Counter* new_Counter(void) {
    gata_Counter* __o = (gata_Counter*)<alloc>(sizeof(gata_Counter));
    *__o = (gata_Counter){0};                // zero everything
    <obj_init>(__o, 0);                       // header: count = 1, destructor = none
    gata_Counter__init(__o);                  // run the user's _init, if any
    return __o;
}
```

where `<alloc>` and `<obj_init>` stand for whatever C names libgata bound to those roles (Chapter 7). This is `EmitAllocator`. Field initializers (`int n = 5;`) are written in between.

**A destructor** only if the class needs one: it has a `_deinit`, or fields that are themselves managed.

```c
static inline void gata_Counter__dtor(void* _vp) {
    gata_Counter* self = (gata_Counter*)_vp;
    /* call _deinit first, while all fields are alive */
    /* then release each managed field */
}
```

**Methods**, as plain C functions with an explicit `self` parameter:

```c
static inline void gata_Counter_Bump(gata_Counter* self, int32_t by)
{
    self->n = ((int32_t)(self->n + by));
}
```

This is `MethodSig` plus `EmitFunctionBody`. A few things to notice in the body, each of which comes from a rule in the Emitter's `Write` method:

* `self.n` became `self->n`: field access on a class reference uses `->` (on a union or result it uses `.`).
* `self.n + by` is wrapped in `((int32_t)(...))`. That's `NarrowTo`: "pins an integer operator result to the type the front end gave it, which C would otherwise have chosen for itself". C's rule that adding two small integers promotes them to `int` can silently differ from Gata's; so Appa casts the result back to the type it decided on.
* Parameter and local names that happen to be C keywords or macros (`default`, `int`, `NULL`, `stdin`, ...) get a trailing underscore (`Mangler.Local`), so a Gata variable named `default` or `char` doesn't break the C.

### Free functions

Our `Half`, as `Result_int Half(int x)`:

```c
static inline Result_int gata_Half(int32_t x)
{
    if (((int32_t)(x % 2)) != 0)
    {
        return (Result_int){ .has_error = true };
    }
    int32_t __ret0 = ((int32_t)(x / 2));
    return (Result_int){ .value = __ret0, .has_error = false };
}
```

(Names shown readable; in real output Densifier tokens like `__g8` replace `gata_Half` and so on, and temp numbers such as `__ret0` come from one counter shared by the whole program.)

Why `static inline`? `Half` was declared at the file's top level, outside any realm, which makes it a **library function** (`IsLib`). Library code isn't owned by kernel or userspace, so each translation unit gets its own private `static inline` copy. That avoids duplicate-symbol link errors without needing a header to hold the definitions. Code declared *inside* a realm gets ordinary linkage and lives only in that realm's file. (Some library classes consisting purely of native C can go into `shared.h` once; `CanLiveInSharedHeader` decides.)

### The entry function

```c
void gata_kernelspace_main(void) {
    gata_Counter* c = new_Counter();
    ...
    release(c);
}
```

Entry functions keep a fixed, readable name (see Chapter 10's Densifier), because the boot code calls `gata_kernelspace_main` by name. In a *hosted* build the user's entry becomes what `main()` calls instead.

### Expressions

`Write` is a big `switch` mapping expression nodes to C text. Some details:

* **String literals**: `GATA_STRLIT(gata_String, "half=")`, a macro from libgata that builds a static string object (with the sentinel refcount from Chapter 11). Every `?` in the text is escaped to avoid C "trigraph" surprises (`NoTrigraphs`).
* **Fixed-size arrays** are wrapped in a struct (`{ T _[N]; }`) so they can be passed and returned by value; indexing becomes `(arr)._[i]`.
* **Operators** are fully parenthesized (`(a + b)`) so precedence is never the C compiler's problem.
* `debug "msg"` and `panic "msg"` call whatever functions the environment bound to the `env_debug`/`env_panic` roles.

### Native blocks pass through

`native { }` blocks are written out **unchanged** (re-indented): `EmitNativeBlock` and `TrimC` just strip common leading whitespace. They go into the right buffer by the `@preamble(...)` target (`kernel`, `user`, `boot`).

### Processes and threads

For each process, `EmitProcessState` writes its variables as C `static`s, a state-initializer function, and a tiny **once-gate**:

```c
static volatile int <init>_gate = 0;
static void <init>_enter(void) {
    int _st = 0;
    if (__atomic_compare_exchange_n(&<init>_gate, &_st, 1, 0, __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE)) {
        <init>();                                   /* I won the race: initialize */
        __atomic_store_n(&<init>_gate, 2, __ATOMIC_RELEASE);
        return;
    }
    while (__atomic_load_n(&<init>_gate, __ATOMIC_ACQUIRE) != 2) { }   /* wait for the winner */
}
```

Every thread of the process calls `<init>_enter()` first. The first one in does the initialization, and the others spin until it publishes "done" (value 2). This guarantees the process state is initialized exactly once, before any thread uses it, without the programmer writing any locking.

## Layout: from buffers to files

`Layout.Compose` takes the Emitter's output and decides which files exist:

```csharp
if (o.HasKernelRealm && o.HasUserRealm)   -> shared.h, kmain.c, uproc.c, uproc.h, umain.c
else if (o.HasUserRealm)                  -> shared.h, program.c   (a hosted program)
else if (o.HasKernelRealm)                -> shared.h, kmain.c     (kernel only)
```

The two flags come from the environment file's `@preamble` targets, not from your realm blocks. `env.GatOS.g` has both a kernel and a user preamble, so our example produces all five files even though it only writes `realm kernel` (its `uapps()` is empty). `env.hosted.g` has only a user preamble, which is what selects `program.c`.

| File        | What                                                                                     |
| ----------- | ---------------------------------------------------------------------------------------- |
| `shared.h`  | pragma-once guard; forward typedefs, enums, unions, result types, shared library classes |
| `kmain.c`   | kernel preamble + types + forward declarations + function bodies + boot code             |
| `uproc.c`   | userspace code                                                                           |
| `uproc.h`   | forward declarations of every thread entry function                                      |
| `umain.c`   | the **launcher** `uapps()` that creates processes and spawns threads                     |
| `program.c` | everything for a hosted build, plus a generated `main()`                                 |

The **launcher** is generated, not hand-written, and uses no hardcoded names:

```c
void uapps(void) {
    void* __p0 = <env_proc_create>("App");
    <env_thread_spawn>(__p0, "Main", <thread entry>, 1);
}
```

Those `<env_...>` names come from `sym.FloorName(Roles.EnvProcCreate)` etc. (Chapter 7). A background process also gets `<env_proc_hide>(handle)`. Porting GatOS to a different kernel means editing the environment file, not the compiler.

For a hosted build, `HostedMain` writes the C `main`:

```c
int main(int argc, char** argv) {
    gata_argc = argc;
    gata_argv = argv;
    uapps();                  // if any processes
    <user entry>();           // if there's a userspace entry
    return 0;
}
```

### A small touch: decorative headers

Each generated file begins with a decorative banner produced by `Finesse.GenerateKewlHeader(name)`. It's seeded from a SHA-256 hash of the file contents (`ContentSeed`), so the same program always yields byte-identical output. Reproducible builds are a nice property, and this keeps the decoration from breaking it.

## Recap

* The Emitter is deliberately **dumb**: one IR node in, one C fragment out. All decisions were made earlier.
* It writes into **ten buffers** (shared + kernel + user, each split into sections) so C's ordering rules are easy to satisfy.
* Classes become **structs** (header first) + **allocator** + optional **destructor** + **methods with `self`**; unions become **tagged structs**; `throws` results become **`Result_T`**.
* Root-level declarations are **library code** (`static inline`, copied into each unit); realm-level ones live in their realm's file.
* **Layout** assembles buffers into `shared.h`, `kmain.c`, `uproc.c`, `uproc.h`, `umain.c` or `program.c`, and generates the **launcher** and hosted `main()`.

We now have C source files. Chapter 14 covers turning them into a bootable disk.

---

# Chapter 14: The Toolchain, the CLI and `.gconf`

Appa has now produced C source. Up to this point the whole compiler has been pure logic: text in, text out. This chapter covers the remaining half of "make me a bootable OS": the command-line interface you actually type into, the project file that configures it, and the chain of external tools that turns C into something a computer can boot.

## The commands

`Program.cs` is the front door. Its command list:

| Command           | What it does                                                   |
| ----------------- | -------------------------------------------------------------- |
| `appa install`    | Downloads everything Appa needs and sets up its home directory |
| `appa update`     | Re-downloads and overwrites all of that, including Appa itself |
| `appa new <name>` | Creates a new project                                          |
| `appa check`      | Runs the front end only; prints diagnostics, produces nothing  |
| `appa build`      | Full compile; for a GatOS project, produces an ISO             |
| `appa run`        | `build`, then boots the ISO in QEMU                            |
| `appa clean`      | Removes build outputs                                          |
| `appa --version`  | Prints the version                                             |

And options that tweak the build: `--env <file>`, `--entry <file>`, `--stdlib <dir>`, `--werror` (treat warnings as errors), `--emit-sourcemap` (write the Densifier's map), `--pure-transpile` (emit C and stop), and for `run` only: `headless` (no window) and `timeout=<duration>` (`30s`, `5m`, `1h`).

### What `appa install` puts on your disk

One home directory (under your user's local data folder, `appa/`) with five things:

```
appa/
|-- toolchain/   # a cross-compiler (x86_64-elf-gcc), GRUB, xorriso, QEMU: per-OS bundles
|-- libgata/     # the standard library (.g files), downloaded from the Gata repo
|-- envs/        # env.GatOS.g, env.hosted.g
|-- template/    # a copy of the GatOS kernel source (from GatOS's 'appa-template' branch)
`-- bin/         # the appa executable itself
```

The key one to understand is **template**: the GatOS kernel, already written (in C and assembly), sitting there waiting. Appa's job is to slot your compiled Gata code into it.

### What a project looks like

`appa new hello` creates:

```
hello/
|-- hello.gconf   # the project manifest
|-- env.g         # copied from envs/env.GatOS.g
`-- src/
    `-- main.g    # a hello-world with a kernel realm and a userspace process
```

You've seen that `main.g` (a kernel `Main` that prints a message, plus a userspace `foreground process App` with a `thread Main { entry func Run() { ... } }`) in earlier chapters. It's the `Templates.GatOSMain` string in the source.

## `.gconf`: the project manifest

A `.gconf` is a small XML file. It describes *what* to build; Appa owns *how* (all the GCC flags). From `Manifest.cs`:

```xml
<appa>
    <ProjectName>hello</ProjectName>
    <TargetBackend>GatOS</TargetBackend>               <!-- GatOS | Hosted -->
    <BuildMode>Debug</BuildMode>                        <!-- Debug | Release -->
    <OutputType>Framebuffer</OutputType>                <!-- Framebuffer | Serial -->
    <KeyboardSupport>Default</KeyboardSupport>          <!-- Default | External | Hotplug -->
    <CapabilityDiscovery>On</CapabilityDiscovery>       <!-- On | Off -->
</appa>
```

Every element is optional and has a default (the defaults are the first value in each comment, except `ProjectName`, which defaults to the folder name). Here's what each means:

* **`TargetBackend`**: `GatOS` builds a bootable ISO. `Hosted` just writes C for you to compile yourself (Chapter 0).
* **`BuildMode`**: `Debug` allows `debug`/`panic` statements and ships unoptimized with debug info; `Release` compiles with `-O3` and friends, and the type checker turns any `debug` or `panic` statement into the error `G036` (*"'debug' is not allowed in a release build"*). (Separately, `panic` is only valid in the kernel realm: `G031`.)
* **`OutputType`**: print to the **Framebuffer** (the graphical screen) or to the **Serial** port. Serial lets the kernel drop the entire framebuffer subsystem.
* **`KeyboardSupport`**: `Default` is PS/2 only, `External` adds USB keyboards, `Hotplug` also notices when you plug one in later.
* **`CapabilityDiscovery`**: On (default) means Appa infers what the OS must provide (Chapter 10). Off means "assume everything", the escape hatch if some raw `native {}` code uses a feature that Appa can't see.

The reader (`ManifestReader.Load`) is strict in a friendly way: an unknown value gives *"'foo' is not a valid `<BuildMode>`; expected one of: Debug, Release"*, and two `.gconf` files in one folder is an error.

## Capabilities become compiler flags

Remember the four flags from the CapabilityScan (`Mem`, `Input`, `Threads`, `Time`)? `Toolchain.ResolveCaps` combines them with the manifest, and this is where the **implication rules** live. Some capabilities can't exist without others in the kernel, so enabling one forces on the others it needs:

```csharp
bool discover = m.CapabilityDiscovery == CapabilityDiscovery.On;
bool mem = !discover || caps.Mem;        // discovery off = assume everything
...
mem = mem || threads;                    // threads allocate internally
input = input || threads;                // the scheduler UI is wired through the keyboard IRQ
if (m.Keyboard == Keyboard.Hotplug) threads = true;   // hotplug watching runs as a kernel thread
if (m.Keyboard is External or Hotplug) { mem = true; input = true; }   // USB enumeration allocates
if (threads || input) mem = true;        // interrupts need ACPI/APIC, which map memory
if (time) mem = true;                    // the clock needs the timer subsystem
```

Read it as a little dependency chart:

```
 Hotplug --> Threads --> Input --> Mem
                           ^        ^
 External -----------------+        |
                                    |
 Time ------------------------------+
```

Then `CapabilityDefines` turns the result into `-D` macros handed to GCC:

| Macro                                              | When                                       |
| -------------------------------------------------- | ------------------------------------------ |
| `-DGATA_CAP_MEM`                                   | heap allocator included                    |
| `-DGATA_CAP_INPUT`                                 | keyboard/input stack                       |
| `-DGATA_CAP_THREADS` and `-DGATA_RC_ATOMIC=1`      | scheduler + multitasking; refcounts atomic |
| `-DGATA_CAP_TIME`                                  | clock                                      |
| `-DGATA_OUTPUT_SERIAL` or `-DGATA_CAP_FRAMEBUFFER` | from `OutputType`                          |
| `-DGATA_KBD_DEFAULT` / `_EXTERNAL` / `_HOTPLUG`    | from `KeyboardSupport`                     |

GatOS's C code is sprinkled with `#ifdef GATA_CAP_MEM ... #endif`. Whole subsystems vanish from the binary when their macro isn't defined. This is the mechanism behind the "66 KB vs 218 KB kernel" figure from Chapter 10. After a build Appa prints a one-line summary, e.g. `Capabilities: mem framebuffer (keyboard=default)`.

> [!NOTE]
> The README points out that these implication rules exist in three places that must agree: `ResolveCaps` in Appa, `src/kernel/caps.h` in GatOS, and GatOS's own `run.py`. A CI matrix checks them against each other. It's a nice example of a contract between two projects being kept honest by tests.

## `BuildGatOSImage`: from C to ISO

When the target is GatOS, `Toolchain.BuildGatOSImage` takes over. The steps, in order (the progress spinner you see in the terminal reports each of them):

**1. Prepare a workspace.** Copy the entire `template/` (the GatOS kernel source) into a fresh temporary directory.

**2. Drop in the generated C.** `Cli.WriteOutputs(output, kernelSrcDir)` writes `shared.h`, `kmain.c`, `uproc.c`, ... into `src/kernel/` inside that copy. Your Gata is now just some more source files in the kernel tree.

**3. Compile every file.** `CompileAll` finds all `.c` and `.S` (assembly) files and compiles each one **in parallel** (one GCC process per CPU core) with the cross-compiler `x86_64-elf-gcc`:

```csharp
Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, ...)
```

The flags come from `GatosFlags.Common`:

| Flag                                  | Why                                                                                                    |
| ------------------------------------- | ------------------------------------------------------------------------------------------------------ |
| `-m64`                                | 64-bit x86                                                                                             |
| `-ffreestanding -nostdlib`            | there is no operating system or C library underneath us. *We are* the OS.                              |
| `-fno-pic -mcmodel=kernel`            | a position-dependent kernel in the high half of the address space                                      |
| `-mno-red-zone`                       | the "red zone" (a scratch area below the stack pointer) is unsafe when interrupts can fire at any time |
| `-ffunction-sections -fdata-sections` | each function/variable in its own section so the linker can discard unused ones (`--gc-sections`)      |

Release mode adds `-O3` and friends. Kernel files are compiled without the floating-point/SSE registers (`-mno-sse -mno-sse2 -mno-mmx -mno-80387`), because those registers belong to whatever thread got interrupted, and kernel code that touched them would corrupt that thread's state. The exceptions are the two files that need floats, `klibc/stdio.c` and `kernel/kmain.c` (`GatosFlags.FpuAllowed`, mirroring `KERNEL_FPU_ALLOWED` in GatOS's `run.py`), which get `-fno-tree-vectorize` instead.

One subtle rule: your generated userspace file (`kernel/uproc.c`, constant `Toolchain.GeneratedUserTu`) is exempt from some kernel-specific flags. The comment says why: *"Flags that change language semantics must not be applied here."* Your Gata code shouldn't have its meaning altered by kernel-only options.

If any file fails to compile, the remaining jobs are cancelled and GCC's error output is printed.

**4. Link.** `LinkKernel` combines all the compiled `.o` files into one executable, `kernel.bin`, guided by GatOS's **linker script** (`linker.ld`), a file that says where in memory each section goes. It uses link-time optimization (`-flto`) and `--gc-sections` to drop anything unused, then `strip` removes debug symbols.

**5. Make a bootable ISO.** `MakeIso`:

* copies `kernel.bin` into an ISO directory layout,
* runs `grub-mkstandalone` to build a UEFI boot loader (`BOOTX64.EFI`) that has the GRUB config baked in,
* runs `grub-mkrescue` (using `xorriso` to write the actual ISO 9660 image) to produce `GatOS.iso`.

**GRUB** is the bootloader introduced in the GatOS docs: the first program the machine runs after its firmware, which loads the kernel into memory and jumps to it.

**6. Deliver.** The ISO and the bare kernel are copied into your project as `build/<project-name>.iso` and `build/<project-name>.bin` (with the name sanitized for filesystems).

**7. Optionally run.** For `appa run`, `RunQemu` launches the emulator:

```
qemu-system-x86_64 -cdrom <the iso>
    -serial mon:stdio                 <- COM1: boot markers + serial output -> your terminal
    -serial file:artifacts/debug.log  <- COM2: GatOS's own debug log
    -serial file:artifacts/user-debug.log   <- COM3: userspace debug channel
    -cpu kvm64,+smep,+smap            <- enable CPU protections that stop the kernel executing/reading user pages by accident
    [-nographic]                      <- if 'headless'
```

With `timeout=30s` Appa kills QEMU after 30 seconds. That's what makes automated tests possible: boot, wait, check the log, exit. The project has 1,226 tests across 60 files, and some of them boot real images this way.

### Host differences

On macOS the linker is invoked as plain `x86_64-elf-ld` instead of through GCC, and LTO is off (`isMac` checks all over `Toolchain.cs`). On Windows tool names get `.exe`. The `AppaPaths` class keeps all of that out of the build logic.

## The Hosted path

For `TargetBackend` = `Hosted` (or `--pure-transpile`), none of the above happens. `RunBuild` just writes the files to an output folder:

```csharp
if (!emitIso)
{
    string outDir = Path.Combine(root, Cli.TranspileDir);
    Cli.WriteOutputs(output, outDir);
    ...
}
```

You get `shared.h` and `program.c`, and you compile with whatever C compiler you like. This is how language features can be tested in seconds on a developer's machine, without ever booting a VM, and why the environment file for hosted builds (`env.hosted.g`) maps everything onto `libc`.

## Putting the entire build in one picture

```
   hello.gconf + env.g + src/main.g + libgata
                        |
                        v
           +------------------------+
           |   Pipeline.Transpile   |   read, lex and parse every file  (Ch 2-4)
           +------------+-----------+
                        v
           +------------------------+
           |  Pipeline.BuildModule  |   bind, monomorphize, collect, resolve, desugar,
           +------------+-----------+   scan, DCE, densify, ownership  (Ch 5-12)
                        v
           +------------------------+
           |       Validate*        |   environment, floor, intrinsics, structure, cycles
           +------------+-----------+
                        v
           +------------------------+
           |    Emitter + Layout    |   writes shared.h, kmain.c, ...  (Ch 13)
           +------------+-----------+
                        +--------------------------------------------+
                        | GatOS target                               | Hosted target
                        v                                            v
     +-------------------------------------+          +----------------------------+
     |       copy the GatOS template       |          | write shared.h + program.c |
     +------------------+------------------+          +--------------+-------------+
                        v                                            v
     +-------------------------------------+          +----------------------------+
     | gcc every file (parallel, -D flags) |          | you compile them yourself  |
     +------------------+------------------+          +----------------------------+
                        v
     +-------------------------------------+
     |         link -> kernel.bin          |
     +------------------+------------------+
                        v
     +-------------------------------------+
     |       grub + xorriso -> .iso        |
     +------------------+------------------+
                        v
     +-------------------------------------+
     |      qemu boots it  (appa run)      |
     +-------------------------------------+
```

## Recap

* The CLI offers `install / update / new / check / build / run / clean`; `check` stops after the front end, `build` goes all the way.
* A project is a **`.gconf`** manifest, an **environment file**, and your `.g` sources.
* The capability scan's findings are combined with the manifest by **`ResolveCaps`** (with implication rules) and become **`-D` flags** that let GatOS compile out unused subsystems.
* A GatOS build copies the **kernel template**, adds your generated C, compiles every file in parallel with a cross-GCC, **links** with a linker script, and wraps the kernel in a **GRUB** ISO; `run` boots it in **QEMU**.
* A Hosted build just writes C.

One more piece of the puzzle: the compiler's relationship with *you*, when something goes wrong.

---

# Chapter 15: Diagnostics and the End-to-End Recap

You've now seen every stage. This chapter does two things: it explains how the compiler *talks to you* (diagnostics), which is a thread running through all the previous chapters, and then it follows our example program through the **entire** pipeline in one table.

## Part 1: Diagnostics

A **diagnostic** is a message from the compiler: an error ("this is wrong, I can't continue") or a warning ("this is legal, but suspicious"). Appa invests heavily in them. Many compilers treat error messages as an afterthought; Appa's treat them as a feature, and a surprising fraction of the parser and the type checker exists purely to make messages better.

### What a diagnostic is

`Diagnostic.cs` defines the data:

```csharp
internal sealed record Diagnostic(Severity Severity, string Code, string Message, Loc Loc, string[] Hints)
```

* **Severity**: `Error` or `Warning`. Errors stop the build; warnings don't (unless you pass `--werror`).
* **Code**: a stable identifier like `G005`. There are 103 of them, `G000` to `G102`, all declared as constants in the `Codes` class. A stable code means tests, documentation and users can refer to a specific kind of problem without depending on the wording.
* **Message**: states the problem outright.
* **Loc**: a file plus a `TextSpan` (start, length). Remember Chapter 3: every token and every AST node carries one.
* **Hints**: optional extra lines of advice.

The codes are grouped loosely by when I added them instead of by stage, but you'll notice families: `G003`-`G016` are name/type problems, `G021`-`G027` are control-flow and lint, `G044`-`G049` are lexical and syntactic, `G070`-`G084` are lint warnings from the type checker, `G085`-`G091` come from scopes, and so on. When you add a new one you just take the next number.

### The `DiagnosticBag`

All stages share one `DiagnosticBag`. Stages call:

```csharp
diag.Error(Codes.UndefinedVariable, file, span, "'foo' is not defined", hints);
diag.Warn(Codes.ShadowedVariable, file, span, "...", hints);
```

The bag keeps counters (`HasErrors`, `ErrorCount`, `WarningCount`) that the pipeline checks between stages. Three extra features keep the output clean:

1. **`TruncateTo(count)`**: drops everything after the first `count` diagnostics. The pipeline uses it at the start of each monomorphization round (so a round's complaints replace the previous round's instead of piling onto them) and after a parse error (so nonsense from later stages is discarded).
2. **`InstanceScope(instance)`**: while the type checker is working inside a stamped generic instance, an identical `(code, message)` is only reported once for that instance (Chapter 6).
3. **Poison types** (Chapter 8) stop one mistake cascading into many.

### Rendering

`DiagnosticBag.Render` formats a diagnostic in the style popularized by the Rust compiler. Here's the shape (the real thing is in color):

```
main.g:7:21: error[G005]: 'cuont' is not defined
  |
7 |     let int total = cuont + 1;
  |                     ^^^^^
```

The ingredients, from `Render`'s code:

* `file:line:col:` from `src.LineCol(span.Start)`, using only the file's base name.
* The offending source line, with a gutter showing its line number (the gutter width adapts to the number of digits).
* A line of carets `^` of the span's length, placed under the exact characters. (Tabs in the source line are copied into the padding so the carets line up.)
* Each hint on its own `= help: ...` line.

The `SourceSet` / `SourceText` classes (`src/Diagnostics`) hold every file's text for exactly this purpose: that's why `Transpile` registers each file's source with `sources.Add(path, src)` when it reads it.

If a diagnostic has no usable location (e.g. "no @environment file in the build" is about the whole project), it renders as a single line without the snippet.

### "Did you mean?"

`Suggest.Closest(typed, candidates)` computes the Levenshtein edit distance (the minimum number of single-character insertions, deletions or substitutions to turn one string into another) between what you typed and every real candidate, and returns the closest one if the distance is at most half the length of what you typed. The type checker uses it for unknown methods and similar:

```
error[G006]: 'Counter' has no method 'Bmup'
   = help: did you mean 'Bump'?
```

### Reporting: `Pipeline.ReportGataFiles`

At the end of `RunFrontEnd`, `ReportGataFiles` decides what you actually see. Its behavior is a little surprising, so read this carefully:

* It looks through the files in the build **in dependency order** and finds those with errors (or warnings, if `--werror` was passed, except warnings in libgata, which are never held against you).
* It picks **one** failing file to report: preferably one *you* wrote, since the library comes first in dependency order and an error there is "nearly always a symptom" (the source's words).
* It prints **only that file's** diagnostics, sorted by line, then a count summary (`2 errors, 1 warning`), and exits with status 1.

So if two of your files each contain an error, you will see one file's errors first, fix them, and then see the other's. That's deliberate, not a bug.
* If nothing fails, it prints the warnings belonging to non-library files, and a "Checked N files" line.
* Diagnostics that don't belong to any file (the ones with locations like `<runtime>` or `<environment>`, such as a missing `@intrinsic` role or a missing floor bind) are handled last, as "orphans", with the same fail-or-print logic.

> [!NOTE]
> One ordering detail from `RunBuild` is worth knowing: after `RunFrontEnd` returns (which has already exited on any front-end error), `RunBuild` runs the emitter and *then* checks `diag.HasErrors` once more. That's because the emitter itself can still raise errors, e.g. `MissingIntrinsic` when a required `@intrinsic` role is unbound at the moment it needs the C name.

## Part 2: The whole journey, in one table

Here is our example program from Chapter 1, tracked through every stage. (Names are shown readable; real output uses dense tokens.)

| #   | Stage                 | Chapter | What happens to the example                                                                                                                                                                                                                                          |
| --- | --------------------- | ------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1   | **Transpile / load**  | 2       | `main.g` (and `env.g`) read; `import Console/Int/String` followed into libgata; each file lexed + parsed; import graph built.                                                                                                                                        |
| 2   | **Lexer**             | 3       | `let Counter c = new Counter();` → 9 tokens. `$"half={h}"` flattened to `InterpStrStart StrLit { h } InterpStrEnd`.                                                                                                                                                  |
| 3   | **Parser**            | 4       | Tokens → AST: `ClassDecl Counter`, `FuncDecl Half (throws)`, `ContextDecl(kernel){ entry func Main }`. `Half(...) catch {...}` → `CatchCallExpr`.                                                                                                                    |
| 4   | **ScopeBinder**       | 5       | `Main`'s realm gets scope `kernel`. `Counter`, `Half` are root: unchanged.                                                                                                                                                                                           |
| 5   | **Monomorphizer**     | 6       | No user generics. (Libgata's `List[T]` etc. would be stamped if used.)                                                                                                                                                                                               |
| 6   | **SymbolCollector**   | 7       | Registers class `Counter` (field `n`, methods `_init`, `Bump`, `Value`), free function `Half` (throws), entry `Main`. Assigns C names (`gata_Counter_Bump`, `gata_Half`). Binds libgata's `@intrinsic`s.                                                             |
| 7   | **TypeResolver**      | 8       | Resolves every name and call, checks `c.Bump(10)` fits, infers `h`'s type as `int` from the throws call, builds the IR. `x % 2` etc. get casts to the common type.                                                                                                   |
| 8   | **(loop check)**      | 6       | No pending generic seeds, so no second round.                                                                                                                                                                                                                        |
| 9   | **ValidateCNames**    | 1/7     | No two declarations share a C name.                                                                                                                                                                                                                                  |
| 10  | **Desugar**           | 10      | `$"half={h}"` (2 parts) → one `+` concatenation.                                                                                                                                                                                                                     |
| 11  | **CapabilityScan**    | 10      | `new` reachable → `Mem`. No input, time or processes. Output: `-DGATA_CAP_MEM` (+ framebuffer/keyboard defaults).                                                                                                                                                    |
| 12  | **Dce**               | 10      | Everything in libgata not reachable from `Main` (and the ARC roles) is dropped.                                                                                                                                                                                      |
| 13  | **Densifier**         | 10      | `Counter`, its methods, `Half` → `__gN` tokens. `Main` keeps its name.                                                                                                                                                                                               |
| 14  | **Ownership**         | 11, 12  | `c` registered as owner → `release(c)` at the end; `Half`'s `throw;`/`return` become `Result_int` literals; the `catch` becomes `Result_int __res_h = ...; if (__res_h.has_error) h = -1; else h = __res_h.value;`; the concatenated string is hoisted and released. |
| 15  | **Validate***         | 1/7     | `ValidateEnvironment`, `ValidateFloor`, `ValidateIntrinsics`, `ValidateStructure` (exactly one kernel `entry`), `WarnReferenceCycles`.                                                                                                                               |
| 16  | **Emitter**           | 13      | Structs, allocator `new_Counter`, methods, `Result_int` typedef, `gata_kernelspace_main`.                                                                                                                                                                            |
| 17  | **Layout**            | 13      | The GatOS environment has kernel and user preambles: `shared.h`, `kmain.c`, `uproc.c`, `uproc.h`, `umain.c` (with an empty `uapps()`).                                                                                                                              |
| 18  | **Toolchain**         | 14      | Template copied; C added; cross-GCC compiles all files with `-DGATA_CAP_MEM…`; link; GRUB + xorriso → `build/<name>.iso`.                                                                                                                                            |
| 19  | **QEMU** (`appa run`) | 14      | Boots; GatOS runs `gata_kernelspace_main`; prints `half=5` (10 is even, so `Half(10)` = 5).                                                                                                                                                                          |

(The program calls `Bump(10)` so `Value()` is `10`; `10 % 2 == 0`, so `Half` succeeds with `5`. If you changed it to `Bump(7)` the `catch` handler would run and it would print `half=-1`.)

## Part 3: The ten ideas to remember

If you keep only ten things from this document, keep these:

1. **A compiler is a pipeline.** Each stage does one job and hands a transformed program to the next.
2. **The AST records what you wrote; the IR records what you meant.** Names resolved, types attached, overloads chosen.
3. **Names are flattened early.** Realm/process scopes become unique decorated names in the very first semantic pass, so nothing downstream needs scopes.
4. **Monomorphization copies generics into concrete types**, and a loop handles the cases where type checking discovers more work.
5. **The compiler hardcodes no runtime names.** Roles (`@intrinsic(role)`) and the environment file connect it to libgata and the OS.
6. **Lowering turns fancy features into plain ones**: `match`/`switch`/interpolation (Desugar), ARC and `throws`/`defer` (Ownership).
7. **Whole-program knowledge buys leanness**: dead-code elimination and capability inference.
8. **The emitter is deliberately dumb.** Every decision belongs earlier.
9. **Error messages are a feature.** Spans everywhere, hints, poison types, first-error parsing.
10. **Order matters.** When a pass is placed where it is, there is a reason (and the source usually says why).

The next chapter turns all of this into practical advice for working in the source.

---

# Chapter 16: Working on the Compiler

The first fifteen chapters were about *understanding*. This one is about *doing*: finding your way around the source, building and debugging it, making the most common kinds of edits, and avoiding the traps that the rest of the document warned you about, collected in one place.

> [!NOTE]
> File names, line counts (approximate, rounded from v2.2.2) and the lists of places to touch were checked against the source, but if a recipe disagrees with the code, trust the code and the compiler's own error messages.

## Part 1: The source map

Appa is about 21,000 lines of C# in 44 files under `src/`, plus a test project. Here is every file, grouped the same way the pipeline is grouped. The "Chapter" column says where it was explained.

### `src/CLI/` : the driver (Chapters 1, 2, 14, 15)

| File                                                                                                  | Lines     | What lives there                                                                                                                                                                                                                   |
| ----------------------------------------------------------------------------------------------------- | --------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Program.cs`                                                                                          | 500       | The entry point. A `switch` on `args[0]` (`install`, `update`, `new`, `clean`, `build`, `run`, `check`, `help`, `--version`), option parsing, `RunNew`, `RunCheck`, `RunBuild`.                                                    |
| `Pipeline.cs`                                                                                         | 670       | **The most important file to read first.** `Transpile` (import walk), `VisibleModules`, `RunFrontEnd`, `BuildModule` (the monomorphization loop and the pass order), all the `Validate*` checks, `ReportGataFiles`, `DiscoverEnv`. |
| `Toolchain.cs`                                                                                        | 400       | `.gconf` capability resolution, the GCC flag sets, `BuildGatOSImage` (compile, link, strip, GRUB, ISO) and the QEMU launcher.                                                                                                      |
| `Manifest.cs`                                                                                         | 100       | Reading the project's `.gconf` XML.                                                                                                                                                                                                |
| `Installer.cs`, `GitHubDirDownloader.cs`                                                              | 480 + 270 | `appa install` / `update`: downloading the toolchain, libgata and the environment files.                                                                                                                                           |
| `AppaConsts.cs`, `CliUtil.cs`, `Fmt.cs`, `Banner.cs`, `Spin.cs`, `Scratch.cs`, `SingleFileCompile.cs` | small     | Paths and version constants, terminal colors and the spinner, the startup banner, a few helpers. You will rarely need these.                                                                                                       |

### `src/Syntax/` : text to tree (Chapters 3, 4)

| File         | Lines | What lives there                                                                                                      |
| ------------ | ----- | --------------------------------------------------------------------------------------------------------------------- |
| `Token.cs`   | 60    | The `TK` enum: every kind of token.                                                                                   |
| `Lexer.cs`   | 640   | `Tokenize`, the keyword dictionary, the 7 annotations, interpolated strings, `native` blocks.                         |
| `NativeC.cs` | 60    | Helpers for the raw C text inside `native { }` blocks.                                                                |
| `Ast.cs`     | 680   | Every AST node, as C# `record`s. Families: `TopLevel`, `ClassMember`, `Stmt`, `Expr`, `TypeSpec`, `Annotation`.       |
| `Parser.cs`  | 2105  | Recursive descent, the precedence ladder, speculation (`Mark`/`Rewind`), and the "missing `let`" style error helpers. |

### `src/Semantics/` : names, generics, symbols, types (Chapters 5 to 8)

| File                             | Lines     | What lives there                                                                                        |
| -------------------------------- | --------- | ------------------------------------------------------------------------------------------------------- |
| `ScopeTree.cs`, `ScopeBinder.cs` | 150 + 780 | The scope tree and the pass that turns `Name` into `Name@kernel`-style qualified names.                 |
| `Monomorphizer.cs`               | 1020      | Stamping generic classes and unions into concrete copies.                                               |
| `SignatureKey.cs`                | 95       | "Are these two parameter lists the same overload?"                                                      |
| `SymbolTable.cs`                 | 440       | `SymKind`, the `Roles` contract, the `SymbolTable` itself, the `IntrinsicOrNull` / `FloorName` lookups. |
| `SymbolCollector.cs`             | 310       | Pass 1: register every declaration, catch duplicates, then assign C names.                              |
| `TypeResolver.cs`                | **4885**  | The giant. Name resolution, type checking, linting and IR building, in one recursive walk.              |

### `src/IR/` and `src/Lowering/` : the private language and its passes (Chapters 9 to 12)

| File                                                        | Lines              | What lives there                                                                                                                                                                  |
| ----------------------------------------------------------- | ------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Ir.cs`                                                     | 610                | `PrimTypes` (the primitive-type table), `IrType` and `IrTypes` (hash-consing), every `IrExpr` / `IrStmt` node, `IrFunction` / `IrClass` / `IrProcess` / `IrModule`, `Visibility`. |
| `ManagedTypes.cs`                                           | 70                 | Which types are reference counted.                                                                                                                                                |
| `IrWalker.cs`, `IrRewriter.cs`                              | 160 + 500          | The two generic tree traversals that most passes are built on.                                                                                                                    |
| `NodeCoverage.cs`                                           | 65                 | Debug-build assertions that catch "I added a node and forgot a pass".                                                                                                             |
| `Desugar.cs`, `CapabilityScan.cs`, `Dce.cs`, `Densifier.cs` | 150, 100, 210, 170 | The four cleanup passes (Chapter 10).                                                                                                                                             |
| `Ownership.cs`                                              | 1060               | ARC, `throws`, `try`/`catch`, `defer` (Chapters 11 and 12).                                                                                                                       |

### `src/Backend/` : IR to C (Chapter 13)

| File                         | Lines    | What lives there                                                                                                              |
| ---------------------------- | -------- | ----------------------------------------------------------------------------------------------------------------------------- |
| `Emitter.cs`                 | 1460     | Turns IR into C text, into ten separate `CodeWriter`s.                                                                        |
| `Layout.cs`                  | 170      | Sorts those writers into files: `shared.h`, `kmain.c`, `uproc.c`, `program.c` ...                                             |
| `Mangler.cs`, `NameTable.cs` | 370 + 60 | C names for everything, the C reserved-word list, `KernelEntry = "gata_kernelspace_main"`.                                    |
| `CodeWriter.cs`              | 95      | A small indenting string builder.                                                                                             |
| `Finesse.cs`                 | 760      | The decorative header/banner text (seeded from a SHA-256 of the content so the same program always produces the same output). |

### `src/Diagnostics/` : talking to the user (Chapter 15)

`Diagnostic.cs` (the record, the `Codes` list, `Suggest`, `DiagnosticBag` and its renderer), `SourceText.cs` (line/column lookup), `TextSpan.cs` (a start and a length).

### `tests/`

An xunit project (`Appa.Tests.csproj`) with about 60 test files and two small Gata programs used as fixtures (`Fixtures/Boot`, `Fixtures/BootRelease`). The shared helpers are in `Harness/`.

> [!TIP]
> If you only have an hour to get oriented, read `Pipeline.cs` from `RunFrontEnd` down to the end of `BuildModule`. It is about 150 lines, and it is a table of contents for the whole compiler: every pass you have met in this document is called, in order, from there.

## Part 2: Building, running and debugging

You need the **.NET 10 SDK**.

```bash
# run the compiler without publishing it
dotnet run --project Appa.csproj -- --help

# run the whole test suite
dotnet test

# the shipped binary is a native-AOT publish
dotnet publish /p:PublishProfile=Linux-x64      # or Windows-x64, Mac-Arm, Mac-Intel
```

### Looking at what the compiler produced

The most useful debugging tools are in the CLI, not in a debugger:

* **`appa check`** runs the front end only (Chapters 2 to 12, plus the validations) and reports diagnostics. It does not emit C or invoke GCC. Use it when you are working on parsing, name resolution or type checking.
* **`appa build --pure-transpile --env env.g --entry src/main.g`** runs everything up to and including the Emitter, writes the generated C into a `transpilation/` folder next to the entry file (`src/transpilation/` here), and stops *before* the toolchain. Open `program.c` (Hosted) or `kmain.c` / `shared.h` (GatOS) and read what the backend actually wrote.
* **`--emit-sourcemap`** writes a map from the Densifier's unreadable `__gN` names back to the original names. Without it the generated C is very hard to read, by design (Chapter 10).
* **`--werror`** turns warnings into errors. Handy in tests that assert "no warnings".

### Debugging language semantics with normal tools

The **Hosted** target (`TargetBackend` in `.gconf`, with `env.hosted.g`) produces an ordinary C program that runs as a normal process. That means you can put the output under `gdb`, `valgrind` or a sanitizer build (`-fsanitize=address,undefined`) and debug ARC bugs (double release, leak, use after free) without booting a kernel. The test suite does exactly this: its execution tests compile with AddressSanitizer/UndefinedBehaviorSanitizer when a compiler on the machine supports them, and `SanitizerCoverageTests` exists to say loudly when they were silently not switched on (see also `HostedEndToEndTests`, `ArcLifetimeTests`).

### A debugging routine that works

1. **Reproduce with the smallest Gata program** you can. Put it in a scratch project.
2. **Which stage is wrong?** `appa check` fails → front end. `--pure-transpile` output looks wrong → the Ownership pass or the Emitter. The C compiles but behaves wrongly → look at the generated C, usually ownership. The C does not compile → `EmittedCCompilesTests` is the kind of test to copy.
3. **Read the generated C** with `--emit-sourcemap` turned on.
4. **Find the pass** using the table in Part 1 and the end-to-end table in Chapter 15, then read only that pass.
5. **Write the failing test first** (Part 5), then fix it.

## Part 3: Recipes for common edits

Every recipe is built around one fact: **the compiler has no central registry for most things, so a new feature means touching every pass that looks at that kind of node.** The good news is that the compiler tells you when you missed a place (see "Safety nets", below).

### Recipe A: add a new statement (using `defer` as the map)

`defer` is a good model because it touches every layer. If you search for `DeferStmt` and `IrDefer`, you land on exactly these places:

| #   | Layer           | File                                          | What to do                                                                                                                                                                                                                                                        |
| --- | --------------- | --------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1   | Lexer           | `Token.cs`, `Lexer.cs`                        | Add a `TK.Defer` member and a `["defer"] = TK.Defer` line in the `Keywords` dictionary.                                                                                                                                                                           |
| 2   | AST             | `Ast.cs`                                      | Add `record DeferStmt(Stmt Action, TextSpan Span) : Stmt(Span)`.                                                                                                                                                                                                  |
| 3   | Parser          | `Parser.cs`                                   | In `ParseStmtInner`, add `if (At(TK.Defer)) return ParseDeferStmt(s);` and write that method.                                                                                                                                                                     |
| 4   | Monomorphizer   | `Monomorphizer.cs`                            | In `SubStmt`, add a `case DeferStmt` that rebuilds the node with its children substituted (so type arguments inside a generic get replaced). If the statement has nothing to substitute, add it to the "inert" list in `NodeCoverage.AssertInertAstStmt` instead. |
| 5   | Type checker    | `TypeResolver.cs`                             | In `ResolveStmt`, add a `case DeferStmt` that checks rules and returns an `IrDefer`. Also teach the small analyses (`DefinitelyReturns`-style helpers) what the node means: `IrDefer => false` appears in two of them.                                            |
| 6   | IR              | `Ir.cs`                                       | Add `record IrDefer(IrStmt Action) : IrStmt`.                                                                                                                                                                                                                     |
| 7   | Traversals      | `IrWalker.cs`, `IrRewriter.cs`                | Visit the children: a `case IrDefer` in `IrWalker`, and an `Update…` method plus a `case` in `IrRewriter`'s `MapStmt`.                                                                                                                                            |
| 8   | Lowering        | `Ownership.cs`                                | `defer` is lowered away here (`LowerDefer`), so nothing after this pass ever sees an `IrDefer`. A statement that survives to the backend needs this step to leave it alone.                                                                                       |
| 9   | Backend         | `Emitter.cs`                                  | Only needed if the node survives to the backend. `defer` does not, so there is no case.                                                                                                                                                                           |
| 10  | Other IR passes | `Dce.cs`, `CapabilityScan.cs`, `Densifier.cs` | They extend `IrWalker`/`IrRewriter`. If they only need the default "visit children" behavior, you do nothing. If the node has a special meaning to them (it references a function, say), add a case.                                                              |
| 11  | Diagnostics     | `Diagnostic.cs`                               | If it has its own rules, add codes (Recipe D). `defer` has `G062 DeferTransfer`.                                                                                                                                                                                  |
| 12  | Tests           | `tests/`                                      | A parser test, a semantic-diagnostic test, and an execution test (Part 5).                                                                                                                                                                                        |

### Recipe B: add a new expression or IR node

The same list, shorter, since expressions have no frames:

1. `Ast.cs` (AST node) → `Parser.cs` (where in the precedence ladder? New postfix forms go in the postfix loop).
2. `Monomorphizer.SubExpr` (or `NodeCoverage.AssertInertAstExpr` if it has no type arguments).
3. `TypeResolver.ResolveExpr` builds the typed IR node. Remember that **every IR expression has a type**: if you cannot assign one, you have not finished resolving it.
4. `Ir.cs` (new `IrExpr`), then `IrWalker.WalkExpr` and `IrRewriter.MapExpr`. Add it to `NodeCoverage.AssertInertIrExpr` *only* if it has no child expressions.
5. `Ownership.cs`: decide whether the node produces an owned value (a "producer") or just reads one ("borrowed"), as in Chapter 11. This is the step people forget, and it causes leaks or double releases instead of compile errors.
6. `Emitter.cs`: add a case in the expression writer. If you forget, the Emitter throws `UnreachableException: [Emitter] unhandled IrExpr: <name>` instead of silently doing something wrong.

### Recipe C: add a runtime role (a compiler/runtime contract name)

A *role* is a name the compiler needs from the runtime (Chapter 7).

1. Add a constant to `Roles` in `SymbolTable.cs` **and** to the `Roles.All` set below it.
2. If it is part of the environment "floor" (an `env_*` role), add its default name to the `FloorDefaults` table. Otherwise it is a mandatory ARC-style role, and you add it to `ArcRoles` in `Pipeline.ValidateIntrinsics` so a missing binding is an error (`G019`).
3. Annotate the matching libgata function with `@intrinsic(your_role)`.
4. Wherever the compiler needs the name, ask for it: `Role(module, Roles.YourRole)` in lowering passes, `sym.FloorName(...)` for floor roles. Never write the C name directly in the compiler; that is the whole point of the contract.
5. If using it should mean "the program needs this capability", teach `CapabilityScan` (it compares call targets against `FloorName(Roles.EnvRead)` and friends).
6. If DCE must never remove it, add it to the roots list in `Dce.cs`.

### Recipe D: add a diagnostic code

1. Take the next number in `Codes` (`Diagnostic.cs`); the last one is `G102`. Codes are just string constants, so nothing else needs registering.
2. Raise it with `diag.Error(Codes.Yours, file, span, "message", hints)` or `diag.Warn(...)`. Give it a precise span and, whenever possible, a hint. If a typed name was a typo, use `Suggest.Hints(typed, candidates)`.
3. Add a test in `SemanticDiagnosticsTests`, `WarningDiagnosticsTests`, `ParserDiagnosticsTests` or `LexerDiagnosticsTests`, depending on the stage.

### Recipe E: add a primitive type

Primitives are one line in the `PrimTypes.Table` in `Ir.cs`: C spelling, whether it is an integer or a float, its promotion rank, and signedness. Every other predicate (`IsPrim`, `IsIntCanon`, `Rank`, `IntBits`...) derives from the table. Then check the places that have *special* behavior per type: `TypeResolver`'s cast and literal-narrowing code, the stringify role choice (`StringifyInt` vs `StringifyLong` etc.), and the `Mangler`/`CType` function if the new type needs a header.

### Recipe F: add an annotation

The seven annotations (`@intrinsic`, `@preamble`, `@extern`, `@environment`, `@keep`, `@builtin`, `@shadows`) touch four layers: the `switch` in `Lexer.cs` that turns `@name` into a token (`@intrinsic`, `@preamble` and `@builtin` take a parenthesized argument), a new `TK.AtYours` in `Token.cs`, the `Annotation` record in `Ast.cs`, and `ParseAnnotations` in `Parser.cs`. After that the information is available on the declaration, and whatever pass needs it (`SymbolCollector`, `Dce`, `Densifier`...) reads it.

### Recipe G: add a CLI flag or a `.gconf` key

CLI options are parsed in two `switch`es in `Program.cs` (one for `build`/`run`, one for `check`). `.gconf` is read in `Manifest.cs` and interpreted in `Toolchain.ResolveCaps`, where the implication rules live (e.g. enabling threads implies enabling memory). If you add a capability, remember to add its `-D` define there and to `CapabilityScan`.

### Safety nets that exist

Appa is built to complain when you forget a place:

* `NodeCoverage` asserts, **in Debug builds only** (they are `[Conditional("DEBUG")]`), that any node falling into the default arm of `IrWalker`, `IrRewriter` or `Monomorphizer.SubStmt` is on an explicit "has no children" list. Its error message tells you exactly what to add.
* The `Emitter` throws on unknown statements and expressions.
* The test suite includes `NodeCoverageTests`, `GrammarFuzzTests`, `TortureTests` and `CrossFeatureDifferentialTests`, which exercise combinations of features.

> [!CAUTION]
> Release builds do not run `NodeCoverage`. `dotnet test` builds in Debug by default, so you get the assertions there, but if you only ever run a published binary you will not see them.

## Part 4: The gotchas, all in one place

These are traps that each earlier chapter flagged, plus a few extras. They are grouped by where they bite.

### Loading and parsing

1. **Only two files are roots** (the environment file and the entry file). A `.g` file nobody imports is never read. (Chapter 2)
2. **Imports are transitive.** Importing a module lets you see everything *it* imports. (Chapter 2)
3. **The parser stops at the first error.** A file with a syntax error yields exactly one parse error, and every later-stage diagnostic is thrown away after loading. If you are adding syntax and see only one error, that is expected. (Chapters 2, 4)
4. **Parser speculation is `Mark`/`Rewind`.** When you add syntax to a bracketed construct, make sure a failed attempt leaves no state behind (no recorded generic uses, no consumed tokens). (Chapter 4)
5. **Parser depth is capped at 200** (`MaxDepth`), so absurdly nested expressions fail cleanly with an error instead of crashing the compiler.
6. **Interpolated strings are flattened by the Lexer** into ordinary tokens with `{` `}` as punctuation, so `}` inside an interpolation is not a string terminator. (Chapter 3)

### Names and generics

7. **The name flattening happens first.** After `ScopeBinder`, a name like `Helper@kernel` is just an identifier. If you generate a name somewhere later, it has to follow the same convention. (Chapter 5)
8. **`@shadows` is checked in both directions.** Shadowing an outer name without `@shadows` is an error, and `@shadows` with nothing to shadow is an error too (`G088`). (Chapter 5)
9. **Generic classes are stamped by the Monomorphizer, but generic *functions and methods* are stamped by the TypeResolver**, on demand, with inference. That is why the loop in `BuildModule` exists: stamping can discover more work. (Chapter 6)
10. **There is a cap of 6 rounds** (`MaxMonomorphizationRounds`). A program that keeps producing new instantiations stops there. (Chapters 1, 6)
11. **Each round restarts from the pristine parsed programs**, and the diagnostics of the previous round are truncated. A pass that mutates the original AST in place would corrupt the next round. (Chapter 6)
12. **Generic uses are triaged three ways.** A use like `List[int]` written in ordinary code is stamped right away. A use that mentions the type parameters of an enclosing generic *class or union* (say `List[T]` inside `Map[K, V]`) is *deferred* and replayed once its owner has been stamped and `T` means something. A use inside a generic *function* is skipped entirely, because the TypeResolver stamps generic functions on demand. (Chapter 6)

### Symbols and the runtime contract

13. **C names are assigned last** in the collector, because overloads change the mangled name. Don't read `CName` before `AssignCNames` has run. (Chapter 7)
14. **A "ref" difference is not an overload.** Two functions that differ only in `ref` are one signature (`SignatureKey`). (Chapter 7)
15. **Private functions get a hash in their C name** (`gata_f<hash>_Name`), to avoid collisions across files; do not rely on guessing a name. The one fixed name is the kernel entry, `gata_kernelspace_main`. (Chapter 7)
16. **The `Roles` set is closed.** An unknown `@intrinsic(...)` role is an error (`G017`), a duplicate binding is an error (`G018`), and a missing ARC role is an error (`G019`). The `env_*` roles are *optional renames* over defaults like `_env_alloc`. (Chapter 7)
17. **Exactly one `@environment` file.** The compiler hardcodes none of the OS function names. (Chapters 2, 7)

### Type checking

18. **Order of name lookup:** local → process state → class → free function. If something resolves to the wrong thing, check this order. (Chapter 8)
19. **Overload scoring:** exact match costs 0, widening 1, narrowing 2. A tie is `G015`, no candidate is `G016`. (Chapter 8)
20. **Poison type.** After an error, an expression gets `IrType.Error`, and later checks stay quiet about it. If you add a check, skip it when an operand is the poison type or you will report cascades. (Chapter 8)
21. **Throwing calls can't nest** inside other expressions; each needs its own temp and check. (Chapters 8, 12)
22. **In release mode, `debug` is an error** (`G036`); `panic` is allowed only in kernel code (`G031`). (Chapter 8)
23. **`IrType`s are hash-consed.** Equal types are the *same object*, so comparing with `==`/reference equality is correct, but only if you create types through `IrTypes` (`IrTypes.Prim`, `IrTypes.Ptr`...), never with a bare `new`. (Chapter 9)

### Lowering

24. **The pass order is fixed:** … → Desugar → CapabilityScan → **Dce → Densifier → Ownership**. Dce must precede Densifier (it works with real names), and Ownership comes last because the other passes want to see the program *before* retain/release calls are sprinkled through it. (Chapter 10)
25. **The Densifier keeps some names.** Entry points, `@keep` declarations, externs, enums, unions, native types and process state keep their names, so C code that refers to them by name still works. (Chapter 10)
26. **A producer must be released exactly once.** The most common Ownership bug is a new expression that creates an owned value but is treated as borrowed (a leak), or the reverse (a double release). (Chapter 11)
27. **`unsafe` suspends ARC** inside its block. Code there neither retains nor releases. (Chapter 11)
28. **`defer` bodies are re-lowered at every exit**, so their temp names differ per copy, and code size grows with the number of exits. A `defer` body cannot `return`, `break`, `continue`, `throw`, `assign` or `defer` (`G062`), and cannot be a bare declaration (`G072`). (Chapter 12)
29. **`WarnReferenceCycles` (`G101`) is a warning, not a fix.** ARC cannot collect cycles. (Chapter 11)

### Emitting and building

30. **The Emitter should stay dumb.** Make decisions earlier. It still can raise errors (e.g. a missing intrinsic when it needs the C name), so `RunBuild` checks `HasErrors` once more after it. (Chapters 13, 15)
31. **Root-level library declarations are emitted `static inline` per translation unit**, so a library function appears in several C files; do not assume one global definition. (Chapter 13)
32. **Output must be deterministic.** The decorative headers are seeded from a hash of the content and nothing may depend on dictionary iteration order or the clock. `BuildDeterminismTests` compares two builds. (Chapter 13)
33. **The generated userspace file is exempt from some GCC flags** that the kernel files use. (Chapter 14)
34. **Only one failing file is reported per run** (preferring author files over library files); fix it and re-run to see the next. (Chapter 15)

## Part 5: Tests

`dotnet test` runs 1,226 tests. Most do not need anything installed. Here is a map by what you are touching:

| If you change...           | Look at these tests                                                                                                                |
| -------------------------- | ---------------------------------------------------------------------------------------------------------------------------------- |
| The Lexer                  | `LexerTests`, `LexerDiagnosticsTests`                                                                                              |
| The Parser                 | `ParserTests`, `ParserDiagnosticsTests`, `AsOperatorParserTests`, `GrammarFuzzTests`                                               |
| Scopes / names             | `ScopeTreeTests`, `ScopeQualifierTests`, `ScopeHardeningTests`, `ScopeFuzzTests`, `MultiFileTests`, `FileSplitEquivalenceTests`    |
| Generics                   | `GenericMethodsAndAmbiguityTests`, `ContainerGrowthTests`                                                                          |
| Type checking and warnings | `SemanticDiagnosticsTests`, `WarningDiagnosticsTests`, `SemanticFidelityTests`, `LanguageCoreTests`                                |
| Runtime roles              | `IntrinsicValidationTests`                                                                                                         |
| ARC / `throws` / `defer`   | `ArcLifetimeTests`, `CatchCallTests`, `AssignCatchTests`, `MemoryEngineTests`                                                      |
| Cleanup passes             | `CapabilityScanTests`, `NodeCoverageTests`, `SymbolReachabilityExecutionTests`                                                     |
| The Emitter and mangling   | `EmittedCCompilesTests`, `CPortabilityTests`, `ManglingCollisionTests`, `BuildDeterminismTests`, `CompilationIndependenceTests`    |
| The toolchain flags        | `ToolchainFlagsTests`                                                                                                              |
| Whole programs             | `HostedEndToEndTests`, `BootTests`, `CrossFileExecutionTests`, `BookSamplesTests`, `TortureTests`, `CrossFeatureDifferentialTests` |

Two practical notes:

* **Boot tests need the toolchain.** They run `ToolchainProbe.HasGatOSToolchain()` first, and call `Assert.Skip(...)` (so they show as skipped, not failed) unless `appa install` has put GCC, libgata and QEMU in place. The Hosted end-to-end tests need only a normal C compiler.
* **Execution tests are the best kind.** For anything in lowering or the Emitter, the strongest test compiles a small Gata program, runs it and checks its output, as `HostedEndToEndTests` and the Boot fixture do. A test that only checks "the compiler didn't crash" will miss ownership bugs.

You now have the map. The last chapter is a glossary of every term used in this document.

---

# Chapter 17: Glossary

Every piece of jargon used in this document, in plain words, in alphabetical order. The chapter where each idea is explained properly is in brackets.

**`@intrinsic(role)`**: an annotation in libgata that says "this function fills the compiler's `role` slot". How the compiler learns the name of `retain`, `release`, `alloc` and friends without hardcoding them. [Ch 7]

**Annotation**: an `@word` written before a declaration that gives the compiler extra information. There are seven: `@intrinsic`, `@preamble`, `@extern`, `@environment`, `@keep`, `@builtin`, `@shadows`. [Ch 3, 7]

**AOT (ahead-of-time) compilation**: .NET can run a program by compiling it while it runs (JIT) or compile it to a native executable beforehand (AOT). Appa is shipped AOT, which is why `appa` is a single native binary. [Ch 14]

**AST (abstract syntax tree)**: the tree form of your program that the Parser produces. It records *what you wrote*: `if` nodes with a condition and a body, call nodes with a name and arguments. Names are still just text and nothing has a type yet. [Ch 4]

**ARC (automatic reference counting)**: Gata's memory management. Every heap object carries a counter of how many things point to it. `retain` adds one, `release` subtracts one, and at zero the object is freed. Appa's Ownership pass inserts these calls so you never write them. [Ch 11]

**Backend**: the part of the compiler that works with the finished IR and produces output (the Emitter, Layout, Mangler). Compare *front end*. [Ch 1, 13]

**Borrowed**: in Ownership, an expression that *reads* an existing value without creating a new reference (a variable, a field). Nothing needs releasing. Opposite of *producer*. [Ch 11]

**Capability**: one of four things a program might need from the OS: memory (`Mem`), keyboard input (`Input`), time (`Time`), threads (`Threads`). `CapabilityScan` works out which are used, so unused parts of GatOS are left out. [Ch 10, 14]

**`CName`**: the name a declaration will have in the generated C code. [Ch 7]

**Catch (inline)**: `f(x) catch { assign v; }`, handling a `throws` call right where it happens. [Ch 12]

**Closed set**: a list that is fixed in the compiler. The `Roles` set is closed: you cannot invent a new role in Gata code. [Ch 7]

**Code generation / emission**: writing the final output text (here, C). [Ch 13]

**Compiler**: a program that translates a program from one language into another. [Ch 0]

**Cross-compiler**: a compiler that runs on one kind of machine and produces code for another. Appa's bundled GCC runs on your computer and produces x86_64 code for GatOS. [Ch 14]

**DCE (dead code elimination)**: deleting code that can never run. Appa's version is *whole program*: it starts from the entry points and the required runtime hooks and keeps only what is reachable from them. [Ch 10]

**Defer**: a Gata statement that runs an action when the current block is left, however it is left. [Ch 12]

**Definite assignment**: a check that a variable has certainly been given a value on every path before it is read. [Ch 8]

**Densifier**: the pass that renames functions and classes to short tokens like `__g4k` to make the C smaller. Entry points, `@keep` items and a few other names keep their names. It can write a *source map* so you can translate back. [Ch 10]

**Desugar**: rewriting convenient syntax ("syntactic sugar") into simpler syntax. `match`, `switch` and string interpolation become plain `if` chains and string operations. [Ch 10]

**Diagnostic**: a message from the compiler, an error or a warning, with a code like `G005`, a location and optional hints. [Ch 15]

**Dependency order**: an ordering of files so that every file comes after the files it imports. [Ch 2]

**Entry point**: the function where the program starts. In Gata it is marked `entry` and lives in the kernel realm; its C name is `gata_kernelspace_main`. [Ch 1, 7]

**Environment (file)**: the single `@environment` file of a build. It is the bridge between Gata and the platform: it defines `_env_alloc`, `_env_panic` and the rest in native C. There is one for GatOS and one for Hosted. [Ch 2, 7]

**Floor**: the small set of `_env_*` functions the environment file must provide (allocate, print, panic, read, time, create process or thread). The "floor" the rest of the runtime stands on. [Ch 7]

**Front end**: the part of the compiler that *understands* the program: loading, lexing, parsing, scopes, generics, symbols and type checking. It ends with the typed IR. [Ch 1]

**Generic**: a class or function written once with a placeholder type, such as `List[T]`, that works for many types. [Ch 6]

**GatOS**: the small operating system kernel that Gata programs are compiled into. [Ch 0]

**Hash-consing**: making sure equal values are stored once, so that "are these two types the same?" is a single pointer comparison. How the IR's types work. [Ch 9]

**Header (object header)**: the first bytes of every heap object, holding its reference count. [Ch 11, 13]

**Hosted**: the second Appa target. It produces an ordinary C program (`program.c`) that runs as a normal process on your computer, instead of an operating system image. [Ch 0, 14]

**Inference**: working out a type that you did not write, such as `let x = 5;` having type `int`, or `T` in a generic call being `int`. [Ch 6, 8]

**Instantiation**: one concrete use of a generic, like `List[int]`. [Ch 6]

**Interpolated string**: `$"half={h}"`, a string with expressions inside braces. [Ch 3, 10]

**IR (intermediate representation)**: the compiler's private language between Gata and C. Like the AST but with every name resolved, every expression typed and every overload chosen. [Ch 9]

**Kernel / user (visibility)**: where code runs on GatOS. Each IR declaration is `Shared`, `Kernel` or `User`, which decides which C file it ends up in. [Ch 9, 13]

**Lexer**: the stage that reads raw characters and groups them into tokens. Also called a tokenizer or scanner. [Ch 3]

**libgata**: Gata's standard library, written in Gata with some native C. `import Console;` loads `Console.g` from it. [Ch 2, 7]

**Lifecycle (`_init` / `_deinit`)**: the special methods a class can have; `_init` runs after creation and `_deinit` runs just before the object is freed. [Ch 7, 11]

**Lowering**: rewriting something high-level into something simpler and closer to the target. Every pass after the type checker is a lowering. [Ch 10 to 12]

**Mangling (name mangling)**: producing a unique C name for each declaration, like `gata_Counter_Bump` or `Result_int`. Needed because C has no classes, namespaces or overloading. [Ch 7, 13]

**Managed type**: a type that is reference counted (class instances, strings, and the like) as opposed to plain values such as `int`. [Ch 11]

**Mark / Rewind**: the parser's way of *trying* an interpretation, and going back to the saved position if it fails. [Ch 4]

**Monomorphization / Monomorphizer**: "mono" = one, "morph" = shape. The Monomorphizer takes generic code like `List[T]` and, for each concrete use (`List[int]`, `List[String]`), writes out a separate copy with `T` replaced by the real type. C has no generics, so every generic must be turned into specific, concrete code before emission. [Ch 6]

**Native block / native type**: raw C written inside Gata (`native { ... }`, `native type`). Appa copies it through unexamined. [Ch 3, 7]

**Orphan (diagnostic)**: a diagnostic that belongs to no file, such as a missing runtime hook. [Ch 15]

**Overload / overload resolution**: several functions with the same name but different parameter types, and the process of choosing which one a call means. [Ch 7, 8]

**Ownership (pass)**: the lowering pass that inserts retain/release calls and turns `throws`, `try`/`catch` and `defer` into plain C control flow. [Ch 11, 12]

**Parser**: the stage that reads tokens and builds the AST using the language's grammar. [Ch 4]

**Pass**: one stage of the compiler that transforms the program (or checks it). The compiler is a sequence of passes. [Ch 1]

**Poison type**: the special `Error` type given to an expression that already failed to type-check, so later checks stay quiet instead of reporting cascades of follow-up errors. [Ch 8]

**Precedence**: which operators bind tighter, so `a + b * c` means `a + (b * c)`. The Parser encodes it as a ladder of functions. [Ch 4]

**Preamble**: raw C that goes at the top of the generated output (`@preamble`), for `#include` lines and helper definitions. [Ch 7, 13]

**Process (Gata)**: a named bag of threads declared in Gata ("pure deployment topology", in the source's words). It holds no logic itself, but can own *process variables* (shared state initialised once before first use), and runs in the foreground or background. [Ch 5, 13]

**Producer**: in Ownership, an expression that creates a new reference the caller now owns and must eventually release (`new Foo()`, a function returning an object). Opposite of *borrowed*. [Ch 11]

**Qualified name**: a name with its scope attached, like `Helper@kernel`. [Ch 5]

**Realm**: a block that says where its code lives: `realm kernel { ... }` or `realm userspace { ... }`. It also acts as a naming scope. [Ch 5]

**Record (C#)**: a C# type for immutable data. Every AST and IR node is a record. [Ch 4, 9]

**Recursive descent**: a parsing technique where each grammar rule is a function that calls the functions for the rules inside it. [Ch 4]

**Reference cycle**: objects that point to each other, so their counts never reach zero. ARC cannot free them; Appa warns with `G101`. [Ch 11]

**Refcount**: the number stored in an object's header. [Ch 11]

**Role**: a named slot the compiler needs the runtime to fill, such as `alloc` or `release`. [Ch 7]

**Round (monomorphization)**: one pass through scope binding, stamping, symbol collection and type resolution. The compiler repeats rounds, up to 6, until no new generic instances appear. [Ch 1, 6]

**Scope**: a region of code in which certain names are visible. [Ch 5]

**Seed (generic seed)**: a request left by the type checker saying "this generic class or union needs to be stamped for these types", which triggers another round. [Ch 6]

**Shadowing**: declaring a name that hides an outer one with the same name. In Gata the hiding scope must say `@shadows`. [Ch 5]

**Source map**: a file that maps generated names back to the original ones. Written with `--emit-sourcemap`. [Ch 10]

**Span (`TextSpan`)**: a start position and a length in a source file. Every token and node has one, which is how error messages point at the right characters. [Ch 3, 15]

**Stamp**: to produce one concrete copy of a generic with the type parameters replaced. [Ch 6]

**Symbol table**: the compiler's directory of every declaration (classes, fields, methods, functions) with its kind, signature and C name. [Ch 7]

**Template (generic)**: the original generic declaration, kept until its instances are made and then removed. [Ch 6]

**Throws**: a function marked `throws` may fail; callers must handle it. Lowered to a `Result_T` struct. [Ch 12]

**Token**: one meaningful chunk of source text: a keyword, name, number, string or punctuation, plus its location. [Ch 3]

**Translation unit**: in C, one `.c` file together with the headers it includes; the unit the C compiler works on. Appa produces several: `kmain.c`, `uproc.c`, `umain.c` or `program.c`. [Ch 13]

**Transitive closure (of imports)**: all the files reachable by following imports repeatedly. [Ch 2]

**Transpiler (source-to-source compiler)**: a compiler whose output is another high-level language instead of machine code. Appa turns Gata into C. [Ch 0]

**TypeResolver**: the big pass that decides what every name and expression means and what type it has, reports errors and builds the IR. [Ch 8]

**Union (Gata)**: a type that holds one of several possible variants, emitted as a tagged struct in C. [Ch 13]

**Unsafe**: a block in which Gata's reference counting is switched off. [Ch 11]

**Visible modules**: for each file, the set of files it is allowed to see (itself and its transitive imports). [Ch 2]

**Walker / Rewriter**: the two general-purpose tree traversals over the IR. A walker only looks; a rewriter can replace nodes. Most IR passes are built on one of them. [Ch 9, Ch 16]

**Whole-program compilation**: seeing all of the program at once (every file plus the library) instead of one file at a time. It enables dead-code elimination and capability inference. [Ch 0]