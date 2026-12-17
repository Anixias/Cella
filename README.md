# <img src="celvi.png" alt="Celvi icon" width="64px" style="vertical-align: bottom"/> Celvi

[Celvi](https://celvi-lang.org) is a systems programming language. It works at the level of C: raw pointers, no garbage collector, no runtime. On top of that it adds ownership and destructors, read-only pointers, enums with payloads, generics, traits and modules. The compiler is written in C# and generates code with LLVM.

The compiler builds executables and shared or static libraries for 64-bit Windows and Linux, from either system. The standard library has only just started, so programs call C functions through `ext` declarations. The language is still changing and hasn't had a release yet.

## Example

```celvi
mod shapes

ext
{
	printf: fun(format: cstr, ...) -> i32
	malloc: fun(size: usize) -> ptr[f64]
	free: fun(memory: ptr[f64])
}

Shape: enum
{
	circle(radius: f64)
	rect(width: f64, height: f64)
}

area: fun(shape: Shape) -> f64 => match shape
{
	circle(val r) => 3.14159 * r * r
	rect(val w, val h) => w * h
}

Areas: own rec
{
	data: ptr[f64]
	count: usize

	new: op(count: usize)
	{
		self.data = malloc(count * sizeOf(f64))
		self.count = count
	}

	drop: op
	{
		printf("freeing %zu areas\n", self.count)
		free(self.data)
	}
}

fill: fun(areas: ptr[Areas], shapes: array[Shape, 3])
{
	for i in 0..areas.count
	{
		areas.data[i] = area(shapes[i])
	}
}

total: fun(areas: imm[Areas]) -> f64
{
	var sum = 0.0
	for i in 0..areas.count
	{
		sum += areas.data[i]
	}

	ret sum
}

main: fun -> i32
{
	val shapes = [Shape.circle(1.0), Shape.rect(2.0, 3.0), Shape.rect(0.5, 4.0)]
	var areas = Areas(3)
	fill(@areas, shapes)
	printf("total %.2f\n", total(@areas))
	ret 0
}
```

```
total 11.14
freeing 3 areas
```

## Memory and checks

Every value has one owner. A type that owns something, such as one with a `drop` operator, is declared `own rec` or `own enum`, and its `drop` runs when its owner's scope ends. Parameters take values: what can be copied is copied, and the rest moves in. To let a function use a value without taking it, pass its address with `@`, as in `fill(@areas, shapes)` above. `ptr[T]` can be written through and `imm[T]` is read-only. Methods don't need the `@`: `self` is read-only, `mut self` can be changed, and `own self` takes the value.

The compiler reports these as errors:

- using a value after it was moved ("Cannot use moved values")
- writing through a read-only pointer ("Cannot write through read-only pointers")
- returning the address of a local variable, directly or inside another value ("Cannot return addresses of locals")

Beyond that, pointers work as in C: the compiler doesn't check whether a pointer outlives what it points to, whether two pointers reach the same value, or data races. A variable declared without a value starts zeroed. Generated code never allocates; heap memory comes from whatever the program calls, like `malloc` above.

Array indexing is bounds checked in every build, and integer overflow is checked in debug builds. Both can be changed per project. A failed check calls the `panic` operator the file can see, or traps if there isn't one. The standard library's `panic` is visible everywhere: it prints the message and location and ends the program at once, as a crash, without running destructors.

The language also has methods, operators and properties on records, generic constraints, traits with `impl` and `dyn[Trait]` values, lambdas (`fun(x) => x * base`), and `when` for conditional compilation.

## Installing

Celvi installs a small launcher named `celvi`, which manages compiler versions and runs the right one for each project. On Windows, run this in PowerShell:

```
irm https://celvi-lang.org/install.ps1 | iex
```

On Linux:

```
curl -fsSL https://celvi-lang.org/install.sh | sh
```

The installer puts everything in `C:\celvi` or `~/.celvi`, or in `CELVI_HOME` if it's set. It adds the folder to your PATH on Windows and links `~/.local/bin/celvi` on Linux, then installs the latest version.

Windows programs link with Visual Studio's C++ build tools and the Windows SDK when they're installed, and with MinGW-w64 otherwise. On Linux, the compiler needs ICU (`libicu`) and the libstdc++ from GCC 12 or later. Linux programs it builds need glibc 2.34 or later.

## Usage

```
celvi new [name] [--lib] [--gitignore]
celvi build [project, solution or folder] [--release] [--target windows-x64|windows-x64-gnu|linux-x64]
celvi run [project, solution or folder] [--release] [-- program arguments]
celvi docs [project, solution or folder] [--output <folder>] [--target <target>]... [--rebuild]
```

`celvi new game` creates a `game` folder with `game.celp` and a `main.ce` that prints "Hello, World!". Without a name it sets up the current folder. `--lib` makes a static library instead, and `--gitignore` adds a `.gitignore` for `bin/` and `obj/`. If the current folder has a solution, the project is added to it.

`celvi run` builds the program and runs it in the current folder, passing everything after `--` to it, and exits with the program's exit code.

The target defaults to the system you're on. Other options: `--verbose`, `--hints`, `--flag <name>[=true|false]`, `--entry <module.function>`, `--emit-ir`, `--emit-asm`.

`celvi docs` writes a Markdown page for every module, type and trait, made from the `///` comments, to `bin/docs` or the `--output` folder. With several `--target` options, anything that exists only on some systems is marked with their names. Links to the standard library are written as `celvi-std:` followed by the page, and `docs.toml` records the Celvi version they belong to. `index.md` lists the pages by module, each followed by the keyword of what it documents, such as `rec` or `trait`. `--rebuild` clears the folder first, if it holds nothing but documentation. It exits with 1 when a comment has a problem.

`celvi bind` generates bindings from a C library's headers. Install it with `celvi install bind`. It needs LLVM installed, with `clang` and `libclang`:

```
celvi bind <library.toml> --include <folder>
```

The [documentation](https://celvi-lang.org/docs/binding-c-libraries.html) covers the settings in `library.toml`.

The launcher's own commands:

```
celvi install [version]     Install a version, the latest when none is given
celvi install bind          Install or update celvi bind
celvi uninstall <version>   Remove a version
celvi uninstall bind        Remove celvi bind
celvi list                  List installed and available versions
celvi list --installed      List installed versions, newest first
celvi self update           Update the launcher
celvi self uninstall        Remove Celvi completely
```

A project is a `.celp` file in TOML:

```toml
OutputType = "Executable"
CelviVersion = "0.1.0"

[[ProjectReferences]]
Path = 'geometry/geometry.celp'

[When.release]
BoundsChecks = false
```

`CelviVersion` pins the version that builds the project. Without a pin, the newest installed version builds it. Editors use the newest installed version that still reads the project's code. `celvi +0.1.0 build` uses another installed version for one command.

`OutputType` is `Executable`, `WindowedExecutable`, `SharedLibrary` or `StaticLibrary`. Other settings are `AssemblyName`, `SystemLinkPreference`, `BoundsChecks`, `OverflowChecks`, `DebugInfo`, `Referenceable`, `Flags`, `Lints`, `Naming`, `Imports`, `Prelude`, `Content` and `StandardLibrary`. Output goes to the project's `bin` folder. `Content` lists files and folders to copy next to a program, with `*`, `?` and `**` wildcards, and a C library's DLL or `.so` beside its import library is copied there too.

A solution is a `.cels` file that lists the projects to work on:

```toml
Projects = [
	'game/game.celp',
	'tools/packer/packer.celp',
]
```

In a folder with a solution, builds and editors use the listed projects and the ones they reference. Without one, they use every project in the folder. Paths are relative to the solution, or absolute. A folder can have only one solution.

Every project references the standard library. Set `StandardLibrary = "Core"` to use only the part that doesn't need an operating system, or `"None"` to leave it out.

## Editors

Each release includes a VS Code extension and a Rider plugin. They highlight Celvi code and run the language server (`celvi lsp`) for diagnostics, hover, go-to-definition, find usages and completion. Both show Celvi projects in the sidebar with their files and references, create new projects, and edit a project's settings and references in a form that rewrites only the lines it changes. With a solution, the sidebar shows its projects, and you can create, add and remove them there.

## Building

You need the .NET 10 SDK, PowerShell 7, and the linker and libraries for each target. The build takes them from the Celvi folder the installer uses: `CELVI_HOME`, or `C:\celvi` or `~/.celvi`. Without an installed Celvi, fetch them into a folder and set `CELVI_HOME` to it:

```
pwsh tools/fetch-components.ps1 -Output <folder>
```

The build uses the component versions named in `components.json` and puts the linker next to the compiler, in `src/csharp/Celvi.Compiler/bin/<configuration>/net10.0/<runtime>`, with the `toolchains` folder beside it.

```
dotnet build src/csharp/Celvi.sln
```

[docs/maintaining.md](docs/maintaining.md) covers releases, components, and adding targets and hosts.

## Tests

```
dotnet test --project src/csharp/Celvi.Tests/Celvi.Tests.csproj
```

The tests are golden files in `src/csharp/Celvi.Tests/Cases`, plus the standard library's cases in `src/std/tests`. Each case is compiled and run for every target it has expected output for. On Windows, Linux programs run through WSL and are skipped without it. Cases that include C files need clang, taken from `CELVI_TEST_CLANG`, `PATH`, or the default LLVM install on Windows, and are skipped without it.

## License

Celvi is under the [Apache License 2.0 with the LLVM exception](LICENSE). You can use it for anything, change it and fork it, and contributions to it come under the same license. Programs you build with it are yours and don't need to carry Celvi's license. Those built for `windows-x64-gnu` need the MinGW-w64 notices described in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

The license covers the code, not the Celvi name and icons. If you release a fork, give it its own name and icons.
