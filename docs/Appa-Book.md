# The Appa Compiler

*A guide to Appa, the Gata-to-C compiler behind GatOS and PawStack, written for someone who has never built a compiler and wants to end up able to fully understand it from the ground up.*

## About this document

**What it is:** A single-file edition of an 18-chapter series (Chapters 0 to 17). It follows one tiny Gata program from source text to a bootable image, stage by stage, then ends with a contributor's guide (source map, edit recipes, gotchas, tests) and a glossary.

**How to read it:** The recommended approach is in order, especially if you are new to compilers. Each chapter builds on the last. If you jump around, read Chapter 1 first (it introduces the example program and the vocabulary), and use the glossary in Chapter 17 whenever a word is unfamiliar. If you want to start contributing, Chapter 16 is the one to keep open.

**What it describes:** Appa 2.2.2. Every Gata sample in it compiles with that version, and the tokens, AST, IR and C shown for the example are that compiler's output, with the Densifier's `__gN` names translated back through the sourcemap. Blocks that are simplified sketches or pseudo-code are labeled as such.

## Contents

1. [Chapter 0: Introduction](#chapter-0-introduction)
2. [Chapter 1: The Pipeline](#chapter-1-the-pipeline)
3. [Chapter 2: Loading Files and Following Imports](#chapter-2-loading-files-and-following-imports)
4. [Chapter 3: The Lexer](#chapter-3-the-lexer)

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

