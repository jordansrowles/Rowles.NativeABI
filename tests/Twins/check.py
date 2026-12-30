"""Calls every function of two libraries that share a header, in one process, and compares the answers.

Usage: check.py <first library> <second library> <header>
"""

import ctypes as c
import re
import sys
import threading

OK, INVALID_ARGUMENT, INVALID_HANDLE, INVALID_STATE, INTERNAL = 0, 1, 2, 12, 99
SCALARS = {
    "bool": c.c_bool, "size_t": c.c_size_t, "float": c.c_float, "double": c.c_double,
    "int8_t": c.c_int8, "uint8_t": c.c_uint8, "int16_t": c.c_int16, "uint16_t": c.c_uint16,
    "int32_t": c.c_int32, "uint32_t": c.c_uint32, "int64_t": c.c_int64, "uint64_t": c.c_uint64,
}


class Text(c.Structure):
    """A string or a buffer."""
    _fields_ = [("data", c.c_void_p), ("len", c.c_size_t)]


class Parameter:
    def __init__(self, text, types):
        self.callback = None
        callback = re.match(r"(\w+) \(\*(\w+)\)\((.*)\)$", text)
        if callback:
            self.type, self.name = "callback", callback[2]
            kinds = [c.c_void_p if "*" in kind else types[kind.strip()] for kind in callback[3].split(",")]
            returns = types[callback[1]] if callback[1] != "void" else None
            self.ctype = c.CFUNCTYPE(returns, *kinds)
            self.callback = self.ctype(lambda *_: True if returns else None)
        else:
            self.type, self.name = text.rsplit(" ", 1)
            self.ctype = c.c_void_p if "*" in self.type else types[self.type]
        self.target = self.type.replace("const", "").replace("*", "").strip()


class Library:
    def __init__(self, path, header):
        with open(header, encoding="utf-8") as file:
            text = file.read()
        self.prefix = re.search(r"^typedef struct (\w+)_error \1_error;", text, re.M)[1]
        self.native = c.CDLL(path)
        self.log = open(path + ".calls.log", "w", encoding="utf-8", buffering=1)
        self.types = dict(SCALARS)
        for underlying, name in re.findall(r"^typedef (\w+) (\w+);", text, re.M):
            self.types[name] = SCALARS[underlying]
        self.handles = set(re.findall(r"^typedef struct (\w+) \1;", text, re.M)) | {"void"}
        self.sizes = {name: int(size) for name, size in re.findall(r"sizeof\((\w+)\) == (\d+)", text)}
        self.sized = set(re.findall(r"^typedef struct (\w+) \{\n +uint32_t struct_size;", text, re.M))
        # The header says which functions release the handle that they are given.
        self.closers = set(re.findall(rf"^/\* (?:[^\n]*, )?closes \w+\b[^\n]*\*/\n[A-Z_0-9]+_API int32_t {self.prefix}_(\w+)\(", text, re.M))
        self.functions = {}
        for name, parameters in re.findall(rf"^[A-Z_0-9]+_API int32_t {self.prefix}_(\w+)\((.*)\);$", text, re.M):
            # Commas inside a callback's own parameter list do not separate parameters.
            parts = re.split(r", (?![^()]*\)(?:,|$))", parameters)
            self.functions[name] = [Parameter(part, self.types) for part in parts]
            function = getattr(self.native, f"{self.prefix}_{name}")
            function.argtypes = [parameter.ctype for parameter in self.functions[name]]
            function.restype = c.c_int32

    def call(self, name, *values):
        """Returns the status and the message of the error, if there is one."""
        # If a call ends the process, the last line names it.
        self.log.write(name + "\n")
        error = c.c_void_p()
        function = getattr(self.native, f"{self.prefix}_{name}")
        status = function(*values, c.byref(error))
        message = None
        if error.value:
            text = Text()
            assert getattr(self.native, self.prefix + "_error_message")(error, c.byref(text), None) == OK
            message = self.take(text)
            assert getattr(self.native, self.prefix + "_free")(error, None) == OK
        assert (status != OK) == bool(message), f"{name} returned {status} with the message {message!r}"
        return status, message

    def take(self, text):
        data = c.string_at(text.data, text.len) if text.data else None
        assert getattr(self.native, self.prefix + "_buffer_free")(c.byref(text), None) == OK
        return data

    def new(self, name):
        handle = c.c_void_p()
        status, message = self.call(name, c.byref(handle))
        assert status == OK, message
        return handle.value

    def close(self, handle):
        """Frees a handle, with the release function of its type if it has one."""
        status, message = self.call("free", handle)
        if status == INVALID_STATE:
            named = re.search(rf"{self.prefix}_(\w+)".encode(), message)
            status, message = self.call(named[1].decode(), handle)
        assert status == OK, message

    def live(self):
        count = c.c_int32(-1)
        assert self.call("live_handles", c.byref(count))[0] == OK
        return count.value

    def is_handle(self, parameter):
        return parameter.type.count("*") == 1 and parameter.target in self.handles

    def is_result(self, parameters, position):
        parameter = parameters[position]
        counted = position + 1 < len(parameters) and parameters[position + 1].name == parameter.name + "_count"
        return "*" in parameter.type and "const" not in parameter.type and not counted and not self.is_handle(parameter)

    def storage(self, parameter, fill):
        """Room for a result. A sized struct says how large it is."""
        room = (c.c_ubyte * 256)(*[fill] * 256)
        if parameter.target in self.sized:
            c.cast(room, c.POINTER(c.c_uint32))[0] = self.sizes[parameter.target]
        return room

    def read(self, parameter, room, keep=None, source=None):
        """A result that can be compared. Handles are different in each library, so they are only counted."""
        if parameter.type.endswith("**"):
            handle = c.cast(room, c.POINTER(c.c_void_p))[0]
            if parameter.target == "void" or not handle:
                return bool(handle)
            # Lists have one type for every kind of item, so there is one for each function that made it.
            # The last one is kept, because the first can be empty.
            several = parameter.target.endswith("_list")
            kind = f"{source} list" if several else parameter.target
            if keep is not None and (several or kind not in keep):
                if kind in keep:
                    self.close(keep[kind])
                keep[kind] = handle
            else:
                self.close(handle)
            return "handle"
        if parameter.target.endswith("_buffer"):
            return self.take(Text.from_buffer(room))
        size = self.sizes.get(parameter.target) or c.sizeof(self.types[parameter.target])
        return bytes(room[:size])


def refuse(library, name, handle, with_results, expected):
    """Every other input is zero or null. A failure must store nothing."""
    parameters = library.functions[name][:-1]
    array = (c.c_void_p * 1)(handle)
    values, results = [], []
    for position, parameter in enumerate(parameters):
        if library.is_result(parameters, position):
            room = library.storage(parameter, 0xEE)
            results.append((parameter, room, bytes(room)))
            values.append(c.addressof(room) if with_results else None)
        elif library.is_handle(parameter):
            values.append(handle)
        elif "* const*" in parameter.type and handle:
            values.append(c.addressof(array))
        elif position and "* const*" in parameters[position - 1].type and handle:
            values.append(1)
        else:
            values.append(parameter.ctype() if parameter.callback else None if parameter.ctype is c.c_void_p else 0)
    status, message = library.call(name, *values)
    assert status in expected, f"{name} returned {status} {message}, expected {sorted(expected)}"
    if status != OK and with_results:
        for parameter, room, before in results:
            # Progress is the one kind of result that a failure stores.
            assert bytes(room) == before or parameter.name == "reached", f"{name} failed but stored {parameter.name}"
    return status, message, [library.read(parameter, room) for parameter, room, _ in results] if status == OK and with_results else None


def refusals(library):
    """Null handles, handles that were freed and handles of another type."""
    answers = []
    anything = set(range(128)) - {INTERNAL}
    stale = library.new("cancel_new")
    library.close(stale)
    for name, parameters in library.functions.items():
        inputs = parameters[:-1]
        method = bool(inputs) and inputs[0].name == "self"
        needs_result = any(library.is_result(inputs, position) for position in range(len(inputs)))
        answers.append((name, "nothing", refuse(library, name, None, False, {INVALID_ARGUMENT} if method or needs_result else anything)))
        answers.append((name, "null", refuse(library, name, None, True, {INVALID_ARGUMENT} if method else anything)))
        if any(library.is_handle(parameter) or "* const*" in parameter.type for parameter in inputs):
            answers.append((name, "stale", refuse(library, name, stale, True, {INVALID_HANDLE} if method else anything)))
            other = library.new("cancel_new")
            answers.append((name, "other", refuse(library, name, other, True, {INVALID_HANDLE} if method else anything)))
            library.call("free", other)
    return answers


def uses(library):
    """Calls every function with ordinary values, on every kind of object that the library can make."""
    answers, made = [], {}
    skipped = {"free", "buffer_free", "live_handles"} | library.closers
    constructors = [name for name in library.functions if re.search(r"(^|_)new(_|$)", name)]
    others = [name for name in library.functions if name not in constructors and name not in skipped
              and not any(parameter.type == "void*" and parameter.name in name for parameter in library.functions[name])]
    # Lists come from other functions, so theirs are last.
    others.sort(key=lambda name: name.startswith("list_"))
    for name in constructors + others:
        parameters = library.functions[name][:-1]
        method = bool(parameters) and library.is_handle(parameters[0])
        for owner in list(made) if method else [None]:
            for variant in range(3):
                values, results, keep = [], [], []
                for position, parameter in enumerate(parameters):
                    previous = values[-1] if values else None
                    if library.is_result(parameters, position):
                        room = library.storage(parameter, 0)
                        results.append((parameter, room))
                        value = c.addressof(room)
                    elif parameter.callback:
                        value = parameter.callback
                    elif library.is_handle(parameter):
                        value = made[owner] if position == 0 and method else made.get(parameter.target)
                    elif parameter.name.endswith("_len") or parameter.name.endswith("_count") and "*" not in parameter.type and previous:
                        value = min(variant + 1, 3) if parameter.name.endswith("_count") else 3
                    elif "* const*" in parameter.type:
                        value = (c.c_void_p * 3)(*[made.get(parameter.target)] * 3)
                    elif parameter.type == "const char*":
                        value = [b"tea", b"ale", b"jam"][variant]
                    elif parameter.target.endswith("_str"):
                        value = (Text * 3)(*[Text(c.cast(c.c_char_p(word), c.c_void_p), 3) for word in (b"oak", b"ash", b"oak")])
                    elif "*" in parameter.type:
                        room = library.storage(parameter, 0)
                        value = room
                    else:
                        value = parameter.ctype(variant).value
                    if isinstance(value, c.Array) or isinstance(value, bytes):
                        keep.append(value)
                        value = c.cast(value, c.c_void_p).value
                    values.append(value)
                status, message = library.call(name, *values)
                answers.append((name, owner, variant, status, message,
                                [library.read(parameter, room, made, name) for parameter, room in results] if status == OK else None))
    for handle in made.values():
        library.close(handle)
    return answers


def busy(library, problems):
    """Threads that make, share and free handles."""
    shared = [library.new("cancel_new") for _ in range(50)]

    def work(number):
        try:
            for turn in range(400):
                own = library.new("cancel_new")
                assert library.call("cancel_trigger", own)[0] == OK
                library.close(own)
                assert library.call("free", own)[0] == INVALID_HANDLE
                # Another thread may free this one first.
                assert library.call("cancel_trigger", shared[turn % 50])[0] in (OK, INVALID_HANDLE)
                if turn % 8 == number:
                    assert library.call("free", shared[turn % 50])[0] in (OK, INVALID_HANDLE)
        except AssertionError as problem:
            problems.append(str(problem) or "A shared handle gave the wrong status.")

    threads = [threading.Thread(target=work, args=(number,)) for number in range(8)]
    return threads, shared


def free_while_used(library):
    """Freeing a handle during a call lets the call finish, and disposes the object after it."""
    gate, gates, answer = c.c_void_p(), c.c_int32(), []
    assert library.call("gate_new", b"side", 4, c.byref(gate))[0] == OK

    def hold():
        text = Text()
        status, message = library.call("gate_hold", gate, 500, c.byref(text))
        answer.append((status, message, library.take(text)))

    thread = threading.Thread(target=hold)
    thread.start()
    thread.join(0.2)
    library.close(gate.value)
    assert library.call("counts_get_gates", c.byref(gates))[0] == OK and gates.value == 1, "The gate closed during the call."
    assert library.call("gate_get_label", gate, c.byref(Text()))[0] == INVALID_HANDLE
    thread.join()
    assert answer == [(OK, None, b"side")], answer
    assert library.call("counts_get_gates", c.byref(gates))[0] == OK and gates.value == 0, "The gate stayed open."


def main():
    first, second = (Library(path, sys.argv[3]) for path in sys.argv[1:3])

    # Each library has handles of its own.
    handle = first.new("cancel_new")
    assert (first.live(), second.live()) == (1, 0)
    first.close(handle)
    assert (first.live(), second.live()) == (0, 0)

    calls = 0
    for check in (refusals, uses):
        answers = check(first), check(second)
        calls += len(answers[0])
        for one, two in zip(*answers):
            assert one == two, f"The libraries differ:\n{one}\n{two}"
        assert len(answers[0]) == len(answers[1])
        assert (first.live(), second.live()) == (0, 0), f"{check.__name__} leaked {first.live()} and {second.live()} handles"

    problems = []
    work = [(library, *busy(library, problems)) for library in (first, second)]
    threads = [thread for _, group, _ in work for thread in group]
    for thread in threads:
        thread.start()
    for thread in threads:
        thread.join()
    assert not problems, problems[0]
    for library, _, shared in work:
        for handle in shared:
            library.call("free", handle)
        assert library.live() == 0
        if "gate_hold" in library.functions:
            free_while_used(library)
            assert library.live() == 0

    used = {answer[0] for answer in answers[0] if answer[3] == OK}
    print(f"{len(first.functions)} functions, {calls} calls")
    print("Only failed:", *sorted(answer for answer in {answer[0] for answer in answers[0]} - used))


main()
