"""Tiny static reader for SWEP definitions. Lua code is NOT executed."""
import re

TOKEN = re.compile(r"""
 (?P<comment>--\[(=*)\[.*?\]\2\]|--[^\n]*|/\*.*?\*/|//[^\n]*)
|(?P<long>\[(?P<eq>=*)\[.*?\](?P=eq)\])
|(?P<str>"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*')
|(?P<num>0x[0-9a-fA-F]+|\d+\.?\d*(?:[eE][+-]?\d+)?|\.\d+)
|(?P<name>[A-Za-z_]\w*)
|(?P<op>\.\.\.|\.\.|==|~=|!=|<=|>=|&&|\|\||::|[^\s])
|(?P<ws>\s+)""", re.S | re.X)


def tokenize(src):
    out = []
    for m in TOKEN.finditer(src):
        kind = m.lastgroup if m.lastgroup != "eq" else "long"
        if kind in ("ws", "comment"):
            continue
        text = m.group()
        if kind == "str":
            text = re.sub(r"\\(.)", r"\1", text[1:-1])
        elif kind == "long":
            text = re.sub(r"^\[=*\[|\]=*\]$", "", text)
            kind = "str"
        out.append((kind, text, m.start(), m.end()))
    return out


class Unknown:
    pass


UNKNOWN = Unknown()


class Parser:
    def __init__(self, src, variables=None):
        self.src, self.t, self.i = src, tokenize(src), 0
        self.vars = variables if variables is not None else {}

    def peek(self, k=0):
        return self.t[self.i + k][1] if self.i + k < len(self.t) and self.t[self.i + k][0] != "str" else None

    def take(self):
        tok = self.t[self.i]
        self.i += 1
        return tok

    def expr(self):
        value = self.term()
        while self.peek() in ("+", "-", "*", "/", ".."):
            op = self.take()[1]
            other = self.term()
            try:
                value = {"+": lambda: value + other, "-": lambda: value - other, "*": lambda: value * other,
                         "/": lambda: value / other, "..": lambda: f"{value}{other}"}[op]()
            except (TypeError, ZeroDivisionError):
                value = UNKNOWN
        return value

    def term(self):
        if self.i >= len(self.t):
            return UNKNOWN
        kind, text, *_ = self.take()
        if kind == "str":
            return text
        if kind == "num":
            return int(text, 16) if text.startswith("0x") else float(text) if any(c in text for c in ".eE") else int(text)
        if text == "-":
            v = self.term()
            return -v if isinstance(v, (int, float)) else UNKNOWN
        if text == "(":
            v = self.expr()
            self.skip_to(")")
            return v
        if text == "{":
            return self.table()
        if kind == "name":
            if text in ("true", "false"):
                return text == "true"
            if text == "nil":
                return None
            path = [text]
            while self.peek() in (".", ":"):
                self.take()
                path.append(self.take()[1])
            full = ".".join(path)
            if self.peek() == "(":
                self.take()
                args = self.list(")")
                if full in ("Model", "Sound", "tostring", "tonumber") and args:
                    return args[0]
                if full in ("Vector", "Angle", "Color"):
                    return tuple(args) if args else (0, 0, 0)
                return UNKNOWN
            return self.vars.get(full, UNKNOWN)
        return UNKNOWN

    def skip_to(self, close):
        depth = 0
        while self.i < len(self.t):
            t = self.take()
            if t[0] == "str":
                continue
            if t[1] in "([{":
                depth += 1
            elif t[1] in ")]}":
                if depth == 0:
                    return
                depth -= 1

    def list(self, close):
        out = []
        while self.i < len(self.t) and self.peek() != close:
            out.append(self.expr())
            while self.i < len(self.t) and self.peek() not in (",", close):
                self.take()
            if self.peek() == ",":
                self.take()
        self.i += 1
        return out

    def table(self):
        out, n = {}, 1
        while self.i < len(self.t) and self.peek() != "}":
            if self.peek(1) == "=" and self.t[self.i][0] == "name":
                key = self.take()[1]
                self.take()
            elif self.peek() == "[":
                self.take()
                key = self.expr()
                self.skip_to("]")
                if self.peek() == "=":
                    self.take()
            else:
                key, n = n, n + 1
            value = self.expr()
            if isinstance(key, (str, int)):
                out[key] = value
            depth = 0
            while self.i < len(self.t) and not (depth == 0 and self.peek() in (",", ";", "}")):
                t = self.take()
                if t[0] != "str" and t[1] in "([{":
                    depth += 1
                elif t[0] != "str" and t[1] in ")]}":
                    depth -= 1
            if self.peek() in (",", ";"):
                self.take()
        self.i += 1
        return out


def parse_swep(src, values=None):
    """Collect top-level SWEP.* assignments. Returns {"Primary.Damage": 10, ...}."""
    values = {} if values is None else values
    p = Parser(src)
    depth = 0
    while p.i < len(p.t):
        kind, text, *_ = p.t[p.i]
        if kind == "name" and text in ("function", "if", "for", "while", "repeat"):
            depth += 1
        elif kind == "name" and text in ("end", "until"):
            depth -= 1
        if depth <= 0 and kind == "name":
            start = p.i
            path = [p.take()[1]]
            while p.peek() == ".":
                p.take()
                path.append(p.take()[1])
            if p.peek() == "=":
                p.take()
                value = p.expr()
                if path[0] == "SWEP":
                    key = ".".join(path[1:])
                    if isinstance(value, dict):
                        for k, v in value.items():
                            values[f"{key}.{k}"] = v
                    values[key] = value
                    p.vars["SWEP." + key] = value
                elif len(path) == 1:
                    p.vars[path[0]] = value
                continue
            p.i = start
        p.i += 1
    return values


def sound_scripts(src):
    """sound.Add{ name=..., sound=... } tables."""
    out = {}
    for m in re.finditer(r"sound\.Add\s*\(\s*\{", src):
        p = Parser(src[m.end():])
        t = p.table()
        snd = t.get("sound")
        files = list(snd.values()) if isinstance(snd, dict) else [snd]
        files = [f for f in files if isinstance(f, str)]
        if isinstance(t.get("name"), str) and files:
            out[t["name"].lower()] = {"files": files, "volume": t.get("volume", 1)}
    return out


def functions(src):
    """Source text of each `function SWEP:Name(...) ... end`."""
    toks = tokenize(src)
    out = {}
    i = 0
    while i < len(toks) - 3:
        if toks[i][1] == "function" and toks[i + 1][1] == "SWEP" and toks[i + 2][1] in (":", "."):
            name, depth, j = toks[i + 3][1], 0, i
            while j < len(toks):
                kind, text = toks[j][0], toks[j][1]
                if kind == "name" and text in ("function", "if", "do", "repeat"):
                    depth += 1
                elif kind == "name" and text in ("end", "until"):
                    depth -= 1
                    if depth == 0:
                        break
                j += 1
            end = toks[min(j, len(toks) - 1)][3]
            out[name] = src[toks[i][2]:end]
            i = j
        i += 1
    return out
