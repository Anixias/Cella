import argparse
import html
import json
import pathlib
import posixpath
import re
import shutil
import subprocess
import sys
import tempfile

SITE = pathlib.Path(__file__).resolve().parent.parent
SOURCE = SITE / "docs" / "src"
OUTPUT = SITE / "out" / "docs"
ADDRESS = "https://celvi-lang.org/docs/"

DEFAULT_PROJECT = 'OutputType = "Executable"\nSystemLinkPreference = "Dynamic"\n'

RESERVED = {
    "true", "false", "null", "undef", "sizeOf", "alignOf", "nameOf", "ret", "var", "val", "const", "if", "else",
    "for", "in", "loop", "while", "do", "break", "cont", "match", "is", "mut", "own", "self", "fun", "dyn",
    "atomic", "when", "new", "default", "drop", "defer", "panic", "use",
}

TOKEN_KINDS = ["type", "struct", "enum", "interface", "typeParameter", "function", "method", "parameter", "variable",
               "property", "enumMember", "keyword", "namespace", "label", "documentationTag"]

MODIFIERS = ["declaration", "readonly", "static", "own", "defaultLibrary", "accessor", "documentation"]

KIND_LETTERS = {"rec": "R", "enum": "E", "union": "U", "trait": "T", "impl": "X"}

FORM_NAMES = {}

PROJECT_TOKENS = {}

TOML_TOKEN = re.compile(r"(#.*)|(\"(?:\\.|[^\"\\\n])*\"|'[^'\n]*'|\b(?:true|false|\d[\d_.]*)\b)")

INTEGER_SUFFIX = r"(?:[iu](?:8|16|32|64|128|size)|f32|f64|u)?"
NUMBER = re.compile(
    r"0[xX][0-9a-fA-F_]+" + INTEGER_SUFFIX + r"|0[bB][01_]+" + INTEGER_SUFFIX + r"|0[oO][0-7_]+" + INTEGER_SUFFIX +
    r"|[0-9][0-9_]*(?:\.[0-9][0-9_]*)?(?:[eE][+-]?[0-9]+)?" + INTEGER_SUFFIX)
IDENTIFIER = re.compile(r"[^\W\d]\w*")
SUFFIX = re.compile(r"(?:[iu](?:8|16|32|64|128|size))")


class BuildError(Exception):
    pass


def tool_paths(repo):
    base = pathlib.Path(repo) / "src" / "csharp"
    output = pathlib.Path("bin") / "Debug" / "net10.0" / "win-x64"
    compiler = base / "Celvi.Compiler" / output / "celvi.exe"
    runner = base / "Celvi.ExampleRunner" / output / "celvi-examples.exe"
    for path in (compiler, runner):
        if not path.exists():
            raise BuildError(f"Missing {path}")
    return compiler, runner, (pathlib.Path(repo) / "version.txt").read_text().strip()


# ---------------------------------------------------------------- examples

class Example:
    def __init__(self, chapter, key):
        self.chapter = chapter
        self.key = key
        self.files = {}
        self.project = None
        self.expects_error = False
        self.compile_only = False
        self.expected_output = None
        self.expected_errors = None
        self.result = None
        self.args = []
        self.options = []
        self.line = 0

    def add_file(self, name, text):
        if name in self.files:
            raise BuildError(f"{self.chapter}: example '{self.key}' declares {name} twice")
        self.files[name] = text


def strip_hidden(text):
    shown, compiled = [], []
    for line in text.split("\n"):
        if line == "~" or line.startswith("~ ") or line.startswith("~\t"):
            compiled.append(line[2:] if len(line) > 1 else "")
            shown.append(None)
        else:
            compiled.append(line)
            shown.append(line)
    return "\n".join(compiled), shown


def run_examples(examples, projects, runner, work):
    manifest = []
    for number, example in enumerate(examples):
        directory = work / "examples" / str(number)
        directory.mkdir(parents=True)
        (directory / "test.celp").write_text(example.project or DEFAULT_PROJECT, encoding="utf-8")
        for name, text in example.files.items():
            path = directory / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text, encoding="utf-8")
        manifest.append({"directory": str(directory), "options": example.options, "arguments": example.args,
                         "runs": not example.compile_only and not example.expects_error})
    manifest_path, results_path = work / "manifest.json", work / "results.json"
    manifest_path.write_text(json.dumps({"examples": manifest, "projects": [
        {"text": text, "isSolution": is_solution} for text, is_solution in projects]}), encoding="utf-8")
    run = subprocess.run([str(runner), str(manifest_path), str(results_path)], capture_output=True)
    if run.returncode or not results_path.exists():
        output = (run.stdout + run.stderr).decode("utf-8", "replace").strip()
        raise BuildError(f"The example runner failed:\n{output}")
    results = json.loads(results_path.read_text(encoding="utf-8"))
    FORM_NAMES.update({name: "keyword" for name in results["keywords"]})
    FORM_NAMES.update({name: "type" for name in results["builtIns"]})
    for project, data in zip(projects, results["projects"]):
        PROJECT_TOKENS[project] = decode_tokens(data)
    for example, result in zip(examples, results["examples"]):
        result["tokens"] = {name: decode_tokens(data or []) for name, data in result["tokens"].items()}
        example.result = result


def check_example(example):
    problems = []
    result = example.result
    diagnostics = result["diagnostics"]
    errors = [d for d in diagnostics if d["severity"] == "error"]
    where = f"{example.chapter}:{example.line}"
    if example.expects_error:
        if result["built"]:
            problems.append(f"{where}: expected a compile error, but it compiled")
        expected = example.expected_errors or []
        actual = [d["message"] for d in errors]
        if len(expected) != len(actual) or any(e not in a for e, a in zip(expected, actual)):
            problems.append(f"{where}: errors differ\n  expected: {expected}\n  actual:   {actual}")
    else:
        if not result["built"]:
            detail = [result["log"].strip()] + [f"{d['severity']} at {d['file']}:{d['line']}:{d['column']}: "
                                                f"{d['message']}" for d in diagnostics]
            problems.append(f"{where}: compilation failed\n" + "\n".join(line for line in detail if line))
        warnings = [d for d in diagnostics if d["severity"] != "error"]
        for warning in warnings:
            problems.append(f"{where}: {warning['severity']} at {warning['line']}:{warning['column']}: "
                            f"{warning['message']}")
        if result["timedOut"]:
            problems.append(f"{where}: the program was stopped after running for a minute")
        if example.expected_output is not None and not example.compile_only:
            actual = (result["runOutput"] or "").rstrip("\n")
            expected = example.expected_output.rstrip("\n")
            if actual != expected:
                problems.append(f"{where}: output differs\n--- expected\n{expected}\n--- actual\n{actual}")
        elif example.expected_output is None and not example.compile_only and result["runOutput"]:
            problems.append(f"{where}: program printed output but the example has no output block:\n"
                            f"{result['runOutput'].rstrip()}")
    return problems


# ---------------------------------------------------------------- semantic tokens

def decode_tokens(data):
    tokens = []
    line = character = 0
    for i in range(0, len(data), 5):
        delta_line, delta_character, length, kind, modifiers = data[i:i + 5]
        line += delta_line
        character = character + delta_character if delta_line == 0 else delta_character
        names = [MODIFIERS[bit] for bit in range(len(MODIFIERS)) if modifiers & (1 << bit)]
        tokens.append((line, character, length, TOKEN_KINDS[kind], names))
    return tokens


# ---------------------------------------------------------------- highlighting

def lex(text, classes, start=0, end=None, stop_at_brace=False):
    end = len(text) if end is None else end
    i = start
    depth = 0
    while i < end:
        c = text[i]
        if c == "\n" or c in " \t\r":
            i += 1
        elif text.startswith("//", i):
            j = text.find("\n", i)
            j = end if j < 0 else j
            mark(classes, i, j, "comment")
            i = j
        elif text.startswith("/*", i):
            level, j = 0, i
            while j < end:
                if text.startswith("/*", j):
                    level += 1
                    j += 2
                elif text.startswith("*/", j):
                    level -= 1
                    j += 2
                    if level == 0:
                        break
                else:
                    j += 1
            mark(classes, i, j, "comment")
            i = j
        elif c == '"':
            i = lex_string(text, classes, i, end)
        elif c == "'":
            j = i + 1
            while j < end and text[j] != "'" and text[j] != "\n":
                j += 2 if text[j] == "\\" else 1
            j = min(j + 1, end)
            suffix = SUFFIX.match(text, j)
            if suffix:
                j = suffix.end()
            mark(classes, i, j, "literal")
            i = j
        elif c.isdigit():
            match = NUMBER.match(text, i)
            j = match.end()
            if text.startswith("..", j - 1) and "." in text[i:j] and not text.startswith("...", j - 1):
                j = text.index(".", i)
            mark(classes, i, j, "literal")
            i = j
        elif c.isalpha() or c == "_":
            match = IDENTIFIER.match(text, i)
            word = match.group(0)
            if word in RESERVED:
                mark(classes, i, match.end(), "keyword")
            i = match.end()
        elif stop_at_brace and c == "{":
            depth += 1
            i += 1
        elif stop_at_brace and c == "}":
            if depth == 0:
                return i
            depth -= 1
            i += 1
        elif stop_at_brace and c == ":" and depth == 0:
            close = text.find("}", i)
            if close < 0:
                return end
            mark(classes, i, close, "literal")
            return close
        else:
            i += 1
    return i


def lex_string(text, classes, start, end):
    i = start + 1
    segment = start
    while i < end and text[i] != "\n":
        c = text[i]
        if c == "\\":
            i += 2
            continue
        if c == '"':
            i += 1
            suffix = SUFFIX.match(text, i)
            if suffix:
                i = suffix.end()
            mark(classes, segment, i, "literal")
            return i
        if c == "{":
            mark(classes, segment, i + 1, "literal")
            close = lex(text, classes, i + 1, end, stop_at_brace=True)
            i = close
            segment = close
            continue
        i += 1
    mark(classes, segment, i, "literal")
    return i


def mark(classes, start, end, name):
    for k in range(start, min(end, len(classes))):
        classes[k] = name


def semantic_class(kind, modifiers):
    if kind == "keyword":
        return "type" if "defaultLibrary" in modifiers else "keyword"
    if kind in ("struct", "enum", "type"):
        return "type"
    if kind == "interface":
        return "trait"
    if kind == "typeParameter":
        return "typeparam"
    if kind in ("function", "method"):
        return "function"
    if kind == "enumMember":
        return "case"
    if kind == "parameter":
        return "parameter"
    if kind == "namespace":
        return "module"
    if kind == "label":
        return "label"
    if kind == "documentationTag":
        return "tag"
    if kind == "property":
        return "field"
    if kind == "variable":
        return "constant" if "static" in modifiers and "readonly" in modifiers else "variable"
    return None


def lex_toml(text, classes):
    for match in TOML_TOKEN.finditer(text):
        mark(classes, match.start(), match.end(), "comment" if match.group(1) else "literal")


def highlight(text, tokens, lexer=lex):
    classes = [None] * len(text)
    lexer(text, classes)
    starts = [0]
    for k, c in enumerate(text):
        if c == "\n":
            starts.append(k + 1)
    for line, character, length, kind, modifiers in tokens:
        if line >= len(starts):
            continue
        offset = starts[line] + character
        name = semantic_class(kind, modifiers)
        if name and (kind == "documentationTag" or "documentation" in modifiers):
            mark(classes, offset, offset + length, f"{name} doc")
        elif name and all(classes[k] != "comment" for k in range(offset, min(offset + length, len(text)))):
            mark(classes, offset, offset + length, name)
    return render_lines(text, classes)


def highlight_forms(text):
    classes = [None] * len(text)
    lex(text, classes)
    for match in IDENTIFIER.finditer(text):
        if classes[match.start()] is None:
            mark(classes, match.start(), match.end(), FORM_NAMES.get(match.group(0), "placeholder"))
    return render_lines(text, classes)


def render_lines(text, classes):
    lines, current, line_classes = [], [], []
    for k, c in enumerate(text + "\n"):
        if c == "\n":
            lines.append(render_runs(current, line_classes))
            current, line_classes = [], []
        else:
            current.append(c)
            line_classes.append(classes[k] if k < len(classes) else None)
    return lines


def render_runs(chars, classes):
    out = []
    k = 0
    while k < len(chars):
        name = classes[k]
        j = k
        while j < len(chars) and classes[j] == name:
            j += 1
        piece = html.escape("".join(chars[k:j]), quote=False)
        names = " ".join(f"c-{part}" for part in (name or "").split() if part != "variable")
        out.append(f'<span class="{names}">{piece}</span>' if names else piece)
        k = j
    return "".join(out)


def visual_column(line, column):
    width = 0
    for c in line[:column - 1]:
        width = (width // 4 + 1) * 4 if c == "\t" else width + 1
    return width


# ---------------------------------------------------------------- markdown

def slugify(text):
    text = re.sub(r"<[^>]+>", "", text)
    text = html.unescape(text).lower()
    text = re.sub(r"[^a-z0-9 _-]", "", text)
    return re.sub(r"[ _]+", "-", text).strip("-") or "section"


def inline(text):
    codes = []

    def keep(match):
        codes.append(f"<code>{html.escape(match.group(2), quote=False)}</code>")
        return f"\0{len(codes) - 1}\0"

    text = inline_text(re.sub(r"(`+)(.+?)\1", keep, text))
    return re.sub(r"\0(\d+)\0", lambda match: codes[int(match.group(1))], text)


def inline_text(text):
    text = html.escape(text, quote=False)
    text = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", text)
    text = re.sub(r"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])", r"<em>\1</em>", text)

    def link(match):
        label, target = match.group(1), match.group(2)
        if not re.match(r"[a-z]+:", target):
            target = re.sub(r"\.md(#|$)", r".html\1", target)
            if target.startswith("introduction.html"):
                target = "index.html" + target[len("introduction.html"):]
        external = ' target="_blank" rel="noopener"' if target.startswith("http") else ""
        return f'<a href="{target}"{external}>{label}</a>'

    return re.sub(r"\[([^\]]+)\]\(([^)\s]+)\)", link, text)


class Page:
    def __init__(self, path, title, part, base, section, kind=None):
        self.path = path
        self.title = title
        self.part = part
        self.kind = kind
        self.name = path.relative_to(base).as_posix()
        self.slug = "index" if self.name == "introduction.md" else self.name[:-3]
        self.root = "../" * self.slug.count("/")
        self.section = section
        self.html = ""
        self.headings = []
        self.examples = []
        self.search = []


FENCE = re.compile(r"^(`{3,})\s*([\w-]*)\s*(.*)$")


def parse_attributes(text):
    attributes = {}
    for item in text.split():
        if "=" in item:
            name, value = item.split("=", 1)
            attributes[name] = value
        else:
            attributes[item] = True
    return attributes


def parse_page(page):
    lines = page.path.read_text(encoding="utf-8").replace("\r\n", "\n").split("\n")
    blocks = []
    i = 0
    while i < len(lines):
        line = lines[i]
        fence = FENCE.match(line)
        if fence:
            marker, language, attributes = fence.group(1), fence.group(2), parse_attributes(fence.group(3))
            body = []
            start = i + 1
            i += 1
            while i < len(lines) and lines[i].rstrip() != marker:
                body.append(lines[i])
                i += 1
            i += 1
            body = "\n".join(body)
            if language == "celvi" and attributes.get("module"):
                body = wrap_example(body)
            blocks.append(("code", language, attributes, body, start))
            continue
        if not line.strip():
            i += 1
            continue
        heading = re.match(r"^(#{1,4})\s+(.*)$", line)
        if heading:
            blocks.append(("heading", len(heading.group(1)), heading.group(2).strip()))
            i += 1
            continue
        if line.startswith("|") and i + 1 < len(lines) and re.match(r"^\|[\s:|-]+\|$", lines[i + 1].strip()):
            rows = []
            while i < len(lines) and lines[i].startswith("|"):
                rows.append(lines[i])
                i += 1
            blocks.append(("table", rows))
            continue
        if line.startswith(">"):
            quoted = []
            while i < len(lines) and lines[i].startswith(">"):
                quoted.append(lines[i][1:].lstrip())
                i += 1
            blocks.append(("note", " ".join(quoted)))
            continue
        if re.match(r"^(\s*)([-*]|\d+\.)\s+", line):
            items = []
            while i < len(lines) and (lines[i].strip() and (re.match(r"^(\s*)([-*]|\d+\.)\s+", lines[i]) or
                                                            lines[i].startswith("  ")) or
                                      not lines[i].strip() and lines[i + 1:i + 2] and
                                      lines[i + 1].startswith("  ") and lines[i + 1].strip()):
                items.append(lines[i])
                i += 1
            blocks.append(("list", items))
            continue
        paragraph = []
        while i < len(lines) and lines[i].strip() and not FENCE.match(lines[i]) and \
                not re.match(r"^(#{1,4})\s", lines[i]) and not re.match(r"^\s*([-*]|\d+\.)\s+", lines[i]) and \
                not lines[i].startswith(">") and not lines[i].startswith("|"):
            paragraph.append(lines[i].strip())
            i += 1
        blocks.append(("paragraph", " ".join(paragraph)))
    return blocks


def wrap_example(body):
    lines = body.split("\n")
    head = 0
    while head < len(lines) and (lines[head].startswith("use ") or not lines[head].strip()):
        head += 1
    return "\n".join(["~ mod example", "~", *lines[:head], "~ main: fun", "~ {", *lines[head:], "~ }"])


def find_types(pages):
    found = {}
    for page in pages:
        blocks = parse_page(page) if page.section == "library" else []
        if len(blocks) > 1 and blocks[1][:2] == ("code", "celvi") and blocks[1][2].get("signature"):
            found.setdefault(page.title, []).append(page.slug)
    return {title: slugs[0] for title, slugs in found.items() if len(slugs) == 1}


def link_types(text, page, types, encoded):
    tokens = []
    for item in encoded.split(",") if encoded else []:
        start, length, name = item.split(":")
        kind, *modifiers = name.split(".")
        offset = int(start)
        line = text.count("\n", 0, offset)
        tokens.append((line, offset - text.rfind("\n", 0, offset) - 1, int(length), kind, modifiers))

    def link(match):
        if types.get(match.group(1), page.slug) == page.slug:
            return match.group(0)
        target = posixpath.relpath(types[match.group(1)], posixpath.dirname(page.slug) or ".")
        return f'<a href="{target}.html">{match.group(0)}</a>'

    return [re.sub(r'<span class="c-(?:type|trait)">(\w+)</span>', link, line) for line in highlight(text, tokens)]


def render_list(items):
    def parse(index, indent):
        out = []
        ordered = None
        while index < len(items):
            line = items[index]
            match = re.match(r"^(\s*)([-*]|\d+\.)\s+(.*)$", line)
            depth = len(match.group(1)) if match else len(line) - len(line.lstrip())
            if depth < indent:
                break
            if match and depth == indent:
                if ordered is None:
                    ordered = match.group(2)[0].isdigit()
                text = match.group(3)
                index += 1
                while index < len(items) and not re.match(r"^\s*([-*]|\d+\.)\s+", items[index]):
                    text += " " + items[index].strip()
                    index += 1
                children = ""
                if index < len(items):
                    child = re.match(r"^(\s*)", items[index]).group(1)
                    if len(child) > indent:
                        children, index = parse(index, len(child))
                out.append(f"<li>{inline(text)}{children}</li>")
            else:
                index += 1
        tag = "ol" if ordered else "ul"
        return f"<{tag}>{''.join(out)}</{tag}>", index

    rendered, _ = parse(0, 0)
    return rendered


def render_table(rows):
    def cells(row):
        text = row.strip()
        text = text[1:] if text.startswith("|") else text
        text = text[:-1] if text.endswith("|") and not text.endswith("\\|") else text
        result, current, ticks, k = [], [], 0, 0
        while k < len(text):
            c = text[k]
            if c == "\\" and k + 1 < len(text) and text[k + 1] == "|":
                current.append("|")
                k += 2
                continue
            if c == "`":
                run = len(text[k:]) - len(text[k:].lstrip("`"))
                ticks = 0 if ticks == run else (run if ticks == 0 else ticks)
                current.append(text[k:k + run])
                k += run
                continue
            if c == "|" and ticks == 0:
                result.append("".join(current).strip())
                current = []
            else:
                current.append(c)
            k += 1
        result.append("".join(current).strip())
        return result

    head = "".join(f"<th>{inline(cell)}</th>" for cell in cells(rows[0]))
    body = "".join("<tr>" + "".join(f"<td>{inline(cell)}</td>" for cell in cells(row)) + "</tr>"
                   for row in rows[2:])
    return f'<div class="table-wrap"><table><thead><tr>{head}</tr></thead><tbody>{body}</tbody></table></div>'


def plain(text):
    return html.unescape(re.sub(r"<[^>]+>", "", inline(text)))


def prepare_examples(page, blocks):
    groups = {}
    last = None
    counter = 0
    for index, block in enumerate(blocks):
        if block[0] != "code":
            continue
        _, language, attributes, body, start = block
        if language == "celvi" and not attributes.get("signature"):
            key = attributes.get("group")
            if key is None:
                counter += 1
                key = f"#{counter}"
            example = groups.get(key)
            if example is None:
                example = Example(page.name, key)
                example.line = start
                groups[key] = example
                page.examples.append(example)
            compiled, _ = strip_hidden(body)
            name = attributes.get("file", "main.ce")
            if attributes.get("error"):
                example.expects_error = True
            if attributes.get("norun"):
                example.compile_only = True
            if attributes.get("module"):
                example.project = DEFAULT_PROJECT + f'Imports = ["{attributes["module"]}.*"]\n'
            example.add_file(name, compiled + "\n")
            last = example
        elif language == "celp" and attributes.get("group"):
            key = attributes["group"]
            example = groups.get(key)
            if example is None:
                example = Example(page.name, key)
                example.line = start
                groups[key] = example
                page.examples.append(example)
            if attributes.get("file") and attributes["file"] != "test.celp":
                example.add_file(attributes["file"], body + "\n")
            else:
                example.project = body + "\n"
        elif language == "output":
            target = groups.get(attributes["group"]) if attributes.get("group") else last
            if target is None:
                raise BuildError(f"{page.path.name}:{start}: output block without an example")
            target.expected_output = body
        elif language == "errors":
            target = groups.get(attributes["group"]) if attributes.get("group") else last
            if target is None:
                raise BuildError(f"{page.path.name}:{start}: errors block without an example")
            target.expected_errors = [line.strip() for line in body.split("\n") if line.strip()]
        elif language == "options":
            last.options = body.split()
        elif language == "args":
            target = last
            target.args = body.split()
    return groups


def render_page(page, blocks, groups, copy_counter, types):
    out = []
    used = set()
    counter = 0
    section = None
    for block in blocks:
        kind = block[0]
        if kind == "heading":
            level, text = block[1], block[2]
            code = re.fullmatch(r"`([^`]+)`", text)
            anchor = html.escape(code.group(1)) if page.section == "library" and code else slugify(inline(text))
            base, n = anchor, 2
            while anchor in used:
                anchor, n = f"{base}-{n}", n + 1
            if level > 1:
                used.add(anchor)
            if level == 1:
                out.append(f"<h1>{inline(text)}</h1>")
                section = {"title": plain(text), "anchor": "", "text": []}
            else:
                out.append(f'<h{level} id="{anchor}"><a class="anchor" href="#{anchor}">{inline(text)}</a>'
                           f'</h{level}>')
                if level <= 3:
                    page.headings.append((level, plain(text), anchor))
                section = {"title": plain(text), "anchor": anchor, "text": []}
            page.search.append(section)
        elif kind == "paragraph":
            out.append(f"<p>{inline(block[1])}</p>")
            if section:
                section["text"].append(plain(block[1]))
        elif kind == "note":
            out.append(f'<div class="note"><p>{inline(block[1])}</p></div>')
            if section:
                section["text"].append(plain(block[1]))
        elif kind == "list":
            out.append(render_list(block[1]))
            if section:
                section["text"].append(" ".join(plain(re.sub(r"^\s*([-*]|\d+\.)\s+", "", item)) for item in block[1]))
        elif kind == "table":
            out.append(render_table(block[1]))
            if section:
                section["text"].append(" ".join(plain(row) for row in block[1][2:]))
        elif kind == "code":
            _, language, attributes, body, start = block
            if language == "celvi" and attributes.get("signature"):
                copy_counter[0] += 1
                out.append(render_block(link_types(body, page, types, attributes.get("tokens")), "celvi", None, body,
                                        copy_counter[0]))
            elif language == "celvi":
                key = attributes.get("group")
                if key is None:
                    counter += 1
                    key = f"#{counter}"
                example = groups[key]
                copy_counter[0] += 1
                out.append(render_celvi(example, attributes.get("file", "main.ce"), body, attributes,
                                        copy_counter[0]))
            elif language == "forms":
                copy_counter[0] += 1
                out.append(render_block(highlight_forms(body), "forms", None, body, copy_counter[0]))
            elif language in ("celp", "cels"):
                copy_counter[0] += 1
                tokens = (groups[attributes["group"]].result["tokens"].get(attributes.get("file", "test.celp"), [])
                          if attributes.get("group") else PROJECT_TOKENS.get((body, language == "cels"), []))
                out.append(render_block(highlight(body, tokens, lex_toml), "toml", attributes.get("file"), body,
                                        copy_counter[0]))
            elif language == "output":
                out.append(f'<div class="output"><div class="label">Output</div>'
                           f'<pre>{html.escape(body, quote=False)}</pre></div>')
            elif language in ("errors", "args", "options"):
                continue
            else:
                copy_counter[0] += 1
                lines = [html.escape(line, quote=False) for line in body.split("\n")]
                out.append(render_block(lines, language or "text", attributes.get("file"), body, copy_counter[0]))
    return re.sub(r'href="celvi-std:([^"#]*)', lambda match: f'href="{page.root}{match.group(1)}.html',
                  "\n".join(out))


def render_block(lines, language, title, raw, number, annotations=None):
    rows = []
    for k, line in enumerate(lines):
        rows.append(f'<span class="line">{line or " "}</span>')
        for annotation in (annotations or {}).get(k, []):
            rows.append(annotation)
    header = f'<div class="code-title">{html.escape(title)}</div>' if title else ""
    copy = (f'<button class="copy" type="button" aria-label="Copy code" data-copy="copy-{number}"></button>'
            f'<textarea hidden id="copy-{number}">{html.escape(raw)}</textarea>')
    return f'<div class="code {language}">{header}{copy}<pre><code>{"".join(rows)}</code></pre></div>'


def render_celvi(example, name, body, attributes, number):
    compiled, shown = strip_hidden(body)
    full = example.files[name]
    tokens = (example.result or {}).get("tokens", {}).get(name, [])
    rendered = highlight(full.rstrip("\n"), tokens)
    lines, mapping = [], {}
    for k, line in enumerate(shown):
        if line is not None:
            mapping[k] = len(lines)
            lines.append(rendered[k] if k < len(rendered) else "")
    annotations = {}
    if example.expects_error and example.result:
        for diagnostic in example.result.get("diagnostics", []):
            if diagnostic["file"] != name or diagnostic["severity"] != "error":
                continue
            source_line = diagnostic["line"] - 1
            target = mapping.get(source_line)
            if target is None:
                continue
            raw_line = full.split("\n")[source_line]
            indent = visual_column(raw_line, diagnostic["column"])
            notes = "".join(f'<span class="diagnostic-note">{html.escape(note)}</span>'
                            for note in diagnostic["notes"])
            annotations.setdefault(target, []).append(
                f'<span class="diagnostic"><span class="squiggle" style="margin-left:{indent}ch;'
                f'width:{max(1, diagnostic["length"])}ch"></span><span class="diagnostic-text" '
                f'style="margin-left:{indent}ch">{html.escape(diagnostic["message"])}{notes}</span></span>')
    title = attributes.get("file") if attributes.get("file") else None
    language = "celvi error" if example.expects_error else "celvi"
    return render_block(lines, language, title, compiled, number, annotations)


# ---------------------------------------------------------------- site

def read_summary(path, base, section):
    parts = []
    current = None
    for line in path.read_text(encoding="utf-8").split("\n"):
        if line.startswith("# "):
            current = {"title": line[2:].strip(), "pages": []}
            parts.append(current)
        else:
            match = re.match(r"^\s*-\s+\[(.+?)\]\((.+?)\)(?::\s*(\w+))?", line)
            if match:
                if current is None:
                    current = {"title": "", "pages": []}
                    parts.append(current)
                current["pages"].append(Page(path.parent / match.group(2), match.group(1), current["title"], base,
                                             section, match.group(3)))
    return parts


def generate_reference(compiler, folder):
    command = [str(compiler), "docs", str(compiler.parent / "lib" / "std"), "--output", str(folder), "--rebuild",
               "--target", "windows-x64-gnu", "--target", "linux-x64"]
    build = subprocess.run(command, capture_output=True, timeout=600)
    output = (build.stdout + build.stderr).decode("utf-8", "replace").replace("\r\n", "\n").strip()
    problems = [f"Standard library reference:\n{output}"] if build.returncode else []
    index = folder / "index.md"
    return (read_summary(index, folder, "library") if index.exists() else []), problems


def sidebar(parts, page):
    def link(entry, label):
        current = ' class="current"' if entry is page else ""
        return f'<a href="{page.root}{entry.slug}.html"{current}>{label}</a>'

    def badge(entry):
        if not entry.kind:
            return ""
        return f'<span class="kind kind-{entry.kind}" title="{entry.kind}">{KIND_LETTERS[entry.kind]}</span>'

    out = []
    number = 0
    for part in [part for part in parts if part["pages"][0].section == page.section]:
        if page.section == "library":
            module, *entries = part["pages"]
            parent, dot, name = html.escape(module.title).rpartition(".")
            summary = link(module, f'<span class="parent">{parent}{dot}</span>{name}')
            items = "".join(f"<li>{link(entry, badge(entry) + html.escape(entry.title))}</li>" for entry in entries)
            opened = " open" if page in part["pages"] else ""
            out.append(f"<details{opened}><summary>{summary}</summary><ul>{items}</ul></details>")
            continue
        if part["title"]:
            out.append(f'<li class="part">{html.escape(part["title"])}</li>')
        for entry in part["pages"]:
            numbered = entry.slug != "index" and entry.section == "guide"
            if numbered:
                number += 1
            label = f'<span class="number">{number}.</span> ' if numbered else ""
            out.append(f"<li>{link(entry, label + html.escape(entry.title))}</li>")
    links = []
    for section, slug, title in (("guide", "index", "Guide"), ("language", "language/index", "Language"),
                                 ("library", "std/index", "Library")):
        current = ' class="current"' if section == page.section else ""
        links.append(f'<a href="{page.root}{slug}.html"{current}>{title}</a>')
    menu = f'<div class="modules">{"".join(out)}</div>' if page.section == "library" else f'<ul>{"".join(out)}</ul>'
    return f'<div class="sections">{"".join(links)}</div>' + menu


def write_pages(parts, selected, version, full):
    template = (SITE / "tools" / "page.html").read_text(encoding="utf-8")
    pages = [page for part in parts for page in part["pages"]]
    search = []
    for page in selected:
        siblings = [other for other in pages if other.section == page.section]
        k = siblings.index(page)
        previous = siblings[k - 1] if k > 0 else None
        following = siblings[k + 1] if k + 1 < len(siblings) else None
        navigation = '<nav class="pager">'
        navigation += (f'<a class="previous" href="{page.root}{previous.slug}.html"><span>Previous</span>'
                       f'{html.escape(previous.title)}</a>' if previous else "<span></span>")
        navigation += (f'<a class="next" href="{page.root}{following.slug}.html"><span>Next</span>'
                       f'{html.escape(following.title)}</a>' if following else "<span></span>")
        navigation += "</nav>"
        toc = "".join(f'<li class="level-{level}"><a href="#{anchor}">{html.escape(text)}</a></li>'
                      for level, text, anchor in page.headings)
        toc = f'<div class="toc-title">On this page</div><ul>{toc}</ul>' if toc else ""
        title = "Celvi Documentation" if page.slug == "index" else f"{page.title} - Celvi Documentation"
        content = (template.replace("{{title}}", html.escape(title))
                   .replace("{{root}}", page.root)
                   .replace("{{canonical}}", f"{ADDRESS}{page.slug}.html")
                   .replace("{{version}}", version)
                   .replace("{{sidebar}}", sidebar(parts, page))
                   .replace("{{content}}", page.html)
                   .replace("{{toc}}", toc)
                   .replace("{{pager}}", navigation))
        (OUTPUT / f"{page.slug}.html").parent.mkdir(parents=True, exist_ok=True)
        (OUTPUT / f"{page.slug}.html").write_text(content, encoding="utf-8", newline="\n")
        for section in page.search:
            search.append({"page": page.title, "title": section["title"],
                           "url": f"{page.slug}.html" + (f"#{section['anchor']}" if section["anchor"] else ""),
                           "text": " ".join(section["text"])[:2000]})
    if full:
        (OUTPUT / "search-index.js").write_text("window.searchIndex = " + json.dumps(search) + ";\n",
                                            encoding="utf-8", newline="\n")


def main():
    parser = argparse.ArgumentParser(description="Builds the Celvi documentation")
    parser.add_argument("--celvi", default=str(SITE.parent), help="the Celvi checkout whose Debug build is used")
    parser.add_argument("--only", action="append", default=[], help="check only these chapter files")
    parser.add_argument("--output", default=str(SITE / "out"), help="the folder the site is written to")
    parser.add_argument("--label", help="the version shown in each page's header")
    arguments = parser.parse_args()

    global OUTPUT
    OUTPUT = pathlib.Path(arguments.output) / "docs"
    compiler, runner, version = tool_paths(arguments.celvi)
    with tempfile.TemporaryDirectory(prefix="celvi-docs-", ignore_cleanup_errors=True) as work:
        return build(arguments, compiler, runner, arguments.label or version, pathlib.Path(work).resolve())


def build(arguments, compiler, runner, version, work):
    parts = read_summary(SOURCE / "SUMMARY.md", SOURCE, "guide")
    parts += read_summary(SOURCE / "language" / "SUMMARY.md", SOURCE, "language")
    reference, problems = generate_reference(compiler, work / "reference")
    parts += reference
    pages = [page for part in parts for page in part["pages"]]
    selected = [page for page in pages if not arguments.only or page.name in arguments.only]
    for page in selected:
        if not page.path.exists():
            raise BuildError(f"Missing {page.path}")

    parsed = {}
    examples = []
    projects = set()
    for page in selected:
        blocks = parse_page(page)
        parsed[page.path] = (blocks, prepare_examples(page, blocks))
        examples.extend(page.examples)
        projects.update((block[3], block[1] == "cels") for block in blocks
                        if block[0] == "code" and block[1] in ("celp", "cels") and not block[2].get("group"))

    run_examples(examples, sorted(projects), runner, work)
    for example in examples:
        problems.extend(check_example(example))

    copy_counter = [0]
    types = find_types(pages)
    for page in selected:
        blocks, groups = parsed[page.path]
        page.html = render_page(page, blocks, groups, copy_counter, types)
    write_pages(parts, selected, version, not arguments.only)
    copy_static(pathlib.Path(arguments.output))
    if not arguments.only:
        problems.extend(check_links(pages))

    print(f"{len(selected)} pages, {len(examples)} examples")
    for problem in problems:
        print(problem, file=sys.stderr)
    return 1 if problems else 0


def copy_static(site):
    for name in ("docs.css", "docs.js"):
        shutil.copy2(SITE / "docs" / name, OUTPUT / name)
    for name in ("index.html", "404.html"):
        shutil.copy2(SITE / name, site / name)
    for name in ("css", "fonts", "img"):
        shutil.copytree(SITE / name, site / name, dirs_exist_ok=True)
    shutil.copy2(SITE / "docs" / "docs.css", site / "css" / "docs.css")


def check_links(pages):
    anchors = {f"{page.slug}.html": set(re.findall(r'id="([^"]+)"', page.html)) for page in pages}
    problems = []
    for page in pages:
        for target in re.findall(r'href="([^"]+)"', page.html):
            if re.match(r"[a-z]+:", target) or target.startswith("/"):
                continue
            name, _, anchor = target.partition("#")
            name = posixpath.normpath(posixpath.join(posixpath.dirname(page.slug), name)) if name else \
                f"{page.slug}.html"
            if name.startswith(".."):
                continue
            if name not in anchors:
                problems.append(f"{page.name}: link to missing page {target}")
            elif anchor and anchor not in anchors[name]:
                problems.append(f"{page.name}: link to missing anchor {target}")
    return problems


if __name__ == "__main__":
    try:
        sys.exit(main())
    except BuildError as error:
        print(error, file=sys.stderr)
        sys.exit(2)
