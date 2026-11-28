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
5. [Chapter 4: The Parser and the AST](#chapter-4-the-parser-and-the-ast)
6. [Chapter 5: Scopes and Names](#chapter-5-scopes-and-names)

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

