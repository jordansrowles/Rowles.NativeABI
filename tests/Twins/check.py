"""Calls every function of two libraries that share a header, in one process, and compares the answers.

Usage: check.py <first library> <second library> <header> <lock>
"""

import ctypes as c
import os
import re
import signal
import sys
import threading
import time
import warnings

if not __debug__:
    sys.exit("The checks are assertions, so do not run Python with -O.")

OK, INVALID_ARGUMENT, INVALID_HANDLE, INVALID_STATE, FORKED, INTERNAL = 0, 1, 2, 12, 14, 99
PATIENCE = 60

# These wait for each other, in free_while_used and wait_together.
WAITING = {"gate_hold", "counts_let_go", "valve_shut"}

# Functions that cannot succeed, and why. Anything else that never succeeds is a gap in these checks.
ALWAYS_FAIL = {
    "err_fail": "It throws the exception that it is asked for.",
    "mem_garden_replant": "It throws after it has set its out parameter.",
    "ops_insist_finish": "Its work always ends with an error.",
}
SCALARS = {
    "bool": c.c_bool, "size_t": c.c_size_t, "float": c.c_float, "double": c.c_double,
    "int8_t": c.c_int8, "uint8_t": c.c_uint8, "int16_t": c.c_int16, "uint16_t": c.c_uint16,
    "int32_t": c.c_int32, "uint32_t": c.c_uint32, "int64_t": c.c_int64, "uint64_t": c.c_uint64,
}

# Handles of these types come from a derived type, because nothing returns one of their own.
DERIVED = {"inh_animal": "inh_dog"}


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
    def __init__(self, path, header, lock):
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
        # The words above a function that say what its C types cannot.
        self.notes = dict((name, notes) for notes, name in
                          re.findall(rf"^/\* ([^\n]*) \*/\n[A-Z_0-9]+_API int32_t {self.prefix}_(\w+)\(", text, re.M))
        self.constants = {}
        for name, value in re.findall(r"^#define \w+ \(\((\w+)\)\((-?\d+U?LL|INT64_MIN)\)\)", text, re.M):
            self.constants.setdefault(name, []).append(-2**63 if value == "INT64_MIN" else int(value.rstrip("UL")))
        self.flags = {row[0] for row in lock if row[2].startswith("flags ")}
        self.succeeded = set()
        self.functions = {}
        # An operation has a function that starts it and one that takes its result.
        self.operations = set(re.findall(rf"^[A-Z_0-9]+_API int32_t {self.prefix}_(\w+)_start\(.*{self.prefix}_operation\*\* result,", text, re.M))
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
        if status == OK:
            self.succeeded.add(name)
        message = None
        if error.value:
            text = Text()
            assert getattr(self.native, self.prefix + "_error_message")(error, c.byref(text), None) == OK
            message = self.take(text)
            kept = c.c_int32()
            assert getattr(self.native, self.prefix + "_error_status")(error, c.byref(kept), None) == OK
            assert kept.value == status, f"{name} returned {status}, and its error says {kept.value}"
            if "error_detail" not in self.succeeded:
                assert getattr(self.native, self.prefix + "_error_detail")(error, c.byref(text), None) == OK
                detail = self.take(text)
                assert message in detail and re.search(rb"\nC API [0-9a-f]{64}, library version [^\n]+$", detail), detail
            assert getattr(self.native, self.prefix + "_free")(error, None) == OK
            self.succeeded |= {"error_message", "error_status", "error_detail", "free"}
        assert (status != OK) == bool(message), f"{name} returned {status} with the message {message!r}"
        return status, message

    def take(self, text):
        data = c.string_at(text.data, text.len) if text.data else None
        assert getattr(self.native, self.prefix + "_buffer_free")(c.byref(text), None) == OK
        assert not text.data and text.len == 0
        self.succeeded.add("buffer_free")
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
        if name == "buffer_free":
            # This writable argument owns its input. Never fill it with the output sentinel.
            assert library.call(name, None)[0] == INVALID_ARGUMENT
            empty = Text()
            assert library.call(name, c.byref(empty))[0] == OK
            assert not empty.data and empty.len == 0
            continue
        inputs = parameters[:-1]
        if name in WAITING and not inputs:
            continue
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


def parameter_type(library, parameter):
    return library.types[parameter.target]


def one_mistake(library, name, values):
    """Repeats a call that succeeded with one bad argument at a time. Each must be refused, and store nothing."""
    parameters, answers = library.functions[name][:-1], []
    notes = library.notes.get(name, "")
    optional = {re.sub(r"(?<=[a-z0-9])(?=[A-Z])", "_", word).lower() for word in re.findall(r"(\w+)=optional", notes)}
    bad_text = c.create_string_buffer(b"\xff\xfe\xfd")
    stale = library.new("cancel_new")
    library.close(stale)

    def refused(position, what, value, expected):
        changed, rooms = list(values), []
        for index, parameter in enumerate(parameters):
            if library.is_result(parameters, index):
                room = library.storage(parameter, 0xEE)
                rooms.append((parameter, room, bytes(room)))
                changed[index] = c.addressof(room)
        changed[position] = value
        status, message = library.call(name, *changed)
        assert status == expected, f"{name} returned {status} {message} for {what} {parameters[position].name}, expected {expected}"
        for index, (parameter, room, before) in enumerate(rooms):
            assert bytes(room) == before or parameter.name == "reached", f"{name} failed but stored {parameter.name}"
        answers.append((name, what, parameters[position].name, status, message))

    for position, parameter in enumerate(parameters):
        if library.is_result(parameters, position):
            refused(position, "no room for", None, INVALID_ARGUMENT)
        elif library.is_handle(parameter):
            if parameter.type == "void*":
                continue
            refused(position, "a closed", stale, INVALID_HANDLE)
            if parameter.name not in optional and not parameter.target.endswith("_cancel"):
                refused(position, "no", None, INVALID_ARGUMENT)
        elif parameter.type == "const char*":
            refused(position, "invalid text in", c.addressof(bad_text), INVALID_ARGUMENT)
            refused(position, "a missing", None, INVALID_ARGUMENT)
        elif parameter.target in library.constants and "*" not in parameter.type:
            known, unknown = library.constants[parameter.target], None
            if parameter.target not in library.flags:
                unknown = next(value for value in range(1, 128) if value not in known)
            else:
                # Constants can be combined, so only a bit that none of them has is unknown.
                width = c.sizeof(library.types[parameter.target]) * 8 - 1
                unknown = next((1 << bit for bit in range(width) if not any(value >> bit & 1 for value in known)), None)
            if unknown is not None:
                refused(position, "an unknown", unknown, INVALID_ARGUMENT)
        elif parameter.name.endswith("_count") and values[position]:
            array = position - 1
            if values[array] and "const" in parameters[array].type:
                refused(array, "a missing", None, INVALID_ARGUMENT)
    return answers


def ordinary(library, name, variant, made, receiver=None):
    """Three different sets of values that a function should accept, with room for its results."""
    parameters = library.functions[name][:-1]

    def handle_for(target):
        return made.get(target) or made.get(DERIVED.get(target))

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
            value = receiver if position == 0 and receiver else handle_for(parameter.target)
        elif parameter.name.endswith("_len") or parameter.name.endswith("_count") and "*" not in parameter.type and previous:
            value = min(variant + 1, 3) if parameter.name.endswith("_count") else 3
        elif "* const*" in parameter.type:
            value = (c.c_void_p * 3)(*[handle_for(parameter.target)] * 3)
        elif parameter.target in library.constants:
            known = library.constants[parameter.target]
            wanted = [known[(variant + turn) % len(known)] for turn in range(3)]
            value = (parameter_type(library, parameter) * 3)(*wanted) if "*" in parameter.type else wanted[0]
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
    return values, results, keep


def operation(library, name, made):
    """Starts an operation, waits for it and takes its result. Only its own finish function can do that, once."""
    answers, start, finish = [], name + "_start", name + "_finish"
    for variant in range(3):
        values, results, keep = ordinary(library, start, variant, made)
        status, message = library.call(start, *values)
        answers.append((start, variant, status, message))
        if status != OK:
            continue
        handle, ready = c.cast(results[0][1], c.POINTER(c.c_void_p))[0], c.c_bool()
        assert library.call("operation_wait", handle, PATIENCE * 1000, c.byref(ready))[0] == OK and ready.value, f"{name} did not end"
        mine = {**made, library.prefix + "_operation": handle}
        for other in sorted(library.operations - {name}):
            wrong, room, _ = ordinary(library, other + "_finish", 0, mine)
            assert library.call(other + "_finish", *wrong)[0] == INVALID_HANDLE, f"{other}_finish took {name}"
        inputs, values, results = values, *ordinary(library, finish, 0, mine)[:2]
        if not variant:
            answers += one_mistake(library, start, inputs)
            answers += one_mistake(library, "operation_wait", [handle, 0, c.addressof(ready)])
            answers += one_mistake(library, finish, values)
        status, message = library.call(finish, *values)
        answers.append((finish, variant, status, message, [library.read(parameter, room) for parameter, room in results] if status == OK else None))
        assert library.call(finish, *values)[0] == INVALID_STATE, f"{finish} worked twice"
        library.close(handle)
    return answers


def wait_together(library):
    """Several threads wait for one operation. Others start, finish and drop their own meanwhile."""
    def start(name, *values):
        handle = c.c_void_p()
        assert library.call(name + "_start", *values, c.byref(handle))[0] == OK
        return handle

    def wait(handle, timeout):
        ready = c.c_bool()
        assert library.call("operation_wait", handle, timeout, c.byref(ready))[0] == OK
        return ready.value

    problems, taken = [], []

    def work(number):
        try:
            for turn in range(50):
                own = start("count_geese", number * 100 + turn)
                if turn % 3:
                    library.close(own.value)
                    continue
                count = c.c_int32()
                while library.call("count_geese_finish", own, c.byref(count))[0] == INVALID_STATE:
                    assert not opened.is_set() or wait(own, PATIENCE * 1000), "The operation did not end."
                assert count.value == (number * 100 + turn) * 2, count.value
                library.close(own.value)
        except Exception as problem:
            problems.append(repr(problem))

    def share():
        try:
            assert wait(shared, PATIENCE * 1000)
            count = c.c_int32()
            status = library.call("count_geese_finish", shared, c.byref(count))[0]
            assert (status, count.value) in ((OK, 10), (INVALID_STATE, 0)), (status, count.value)
            taken.append(status)
        except Exception as problem:
            problems.append(repr(problem))

    opened = threading.Event()
    assert library.call("valve_shut")[0] == OK
    shared = start("count_geese", 5)
    threads = [threading.Thread(target=share) for _ in range(4)] + [threading.Thread(target=work, args=(number,)) for number in range(4)]
    for thread in threads:
        thread.start()
    assert not wait(shared, 20), "The valve is shut."
    assert library.call("valve_open")[0] == OK
    opened.set()
    finish(threads)
    assert not problems, problems[0]
    assert sorted(taken) == [OK] + [INVALID_STATE] * 3, taken
    library.close(shared.value)


def uses(library):
    """Calls every function with ordinary values, on every kind of object that the library can make."""
    answers, made, tried = [], {}, set()
    operations = {name + end for name in library.operations for end in ("_start", "_finish")} | {"operation_wait"}
    skipped = {"free", "buffer_free", "live_handles"} | WAITING | library.closers | operations
    constructors = [name for name in library.functions if re.search(r"(^|_)new(_|$)", name)]
    others = [name for name in library.functions if name not in constructors and name not in skipped
              and not any(parameter.type == "void*" and parameter.name in name for parameter in library.functions[name])]
    # Lists come from other functions, so theirs are late. Everything after a cancellation would only be cancelled.
    others.sort(key=lambda name: (name == "cancel_trigger", name.startswith("list_")))
    for name in constructors + sorted(library.operations) + others:
        if name in library.operations:
            answers += operation(library, name, made)
            continue
        parameters = library.functions[name][:-1]
        method = bool(parameters) and library.is_handle(parameters[0])
        for owner in list(made) if method else [None]:
            for variant in range(3):
                values, results, keep = ordinary(library, name, variant, made, made[owner] if method else None)
                status, message = library.call(name, *values)
                answers.append((name, owner, variant, status, message,
                                [library.read(parameter, room, made, name) for parameter, room in results] if status == OK else None))
                if status == OK and name not in tried:
                    tried.add(name)
                    answers += one_mistake(library, name, values)
    if "shed_set_rakes" in library.functions:
        shed = made.pop(library.prefix + "_shed")
        assert library.call("shed_set_rakes", shed, 1)[0] == OK
        assert library.call("shed_close", shed)[0] == INVALID_STATE, "The shed closed with a rake in it."
        assert library.call("shed_set_rakes", shed, 0)[0] == OK
        library.close(shed)
        assert library.call("shed_close", shed)[0] == INVALID_HANDLE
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
        except Exception as problem:  # A thread that ends early must fail the whole check.
            problems.append(repr(problem))

    threads = [threading.Thread(target=work, args=(number,)) for number in range(8)]
    return threads, shared


def free_while_used(library):
    """Freeing a handle during a call lets the call finish, and disposes the object after it."""
    gate, gates, answer = c.c_void_p(), c.c_int32(), []
    assert library.call("gate_new", b"side", 4, c.byref(gate))[0] == OK

    def hold():
        text = Text()
        status, message = library.call("gate_hold", gate, c.byref(text))
        answer.append((status, message, library.take(text)))

    thread = threading.Thread(target=hold)
    thread.start()
    held, end = c.c_int32(), time.monotonic() + PATIENCE
    while not held.value and time.monotonic() < end:
        assert library.call("counts_get_held", c.byref(held))[0] == OK
        time.sleep(0.001)
    assert held.value == 1, "The call did not start."
    library.close(gate.value)
    assert library.call("counts_get_gates", c.byref(gates))[0] == OK and gates.value == 1, "The gate closed during the call."
    assert library.call("gate_get_label", gate, c.byref(Text()))[0] == INVALID_HANDLE
    assert not answer, "The call ended before it was let go."
    assert library.call("counts_let_go")[0] == OK
    finish([thread])
    assert answer == [(OK, None, b"side")], answer
    assert library.call("counts_get_gates", c.byref(gates))[0] == OK and gates.value == 0, "The gate stayed open."


def finish(threads):
    end = time.monotonic() + PATIENCE
    for thread in threads:
        thread.join(max(0, end - time.monotonic()))
        assert not thread.is_alive(), "A thread did not finish."


def fork(library):
    """A fork copies the memory of .NET but not its threads, so the library must refuse to run in the child."""
    with warnings.catch_warnings():
        # Python warns about threads. The child only makes one call and ends.
        warnings.simplefilter("ignore", DeprecationWarning)
        child = os.fork()
    if child == 0:
        signal.alarm(PATIENCE)
        count = c.c_int32(-1)
        status = getattr(library.native, library.prefix + "_live_handles")(c.byref(count), None)
        os._exit(0 if status == FORKED and count.value == -1 else 1)
    assert os.waitpid(child, 0)[1] == 0, "The library ran in a forked process."


def main():
    with open(sys.argv[4], encoding="utf-8") as file:
        lock = [row.split("\t") for row in file if row.count("\t") == 2]
    first, second = (Library(path, sys.argv[3], lock) for path in sys.argv[1:3])

    # A declaration that these checks cannot read would otherwise be left out without a word.
    locked = {row[0] for row in lock if row[2].startswith("int32_t ")}
    read = {f"{first.prefix}_{name}" for name in first.functions}
    assert locked and read == locked, f"The header and the lock differ: {sorted(read ^ locked)}"

    if sys.platform == "linux":
        first.live()
        fork(first)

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
    finish(threads)
    assert not problems, problems[0]
    for library, _, shared in work:
        for handle in shared:
            library.call("free", handle)
        assert library.live() == 0
        if "gate_hold" in library.functions:
            free_while_used(library)
            assert library.live() == 0
        if "valve_shut" in library.functions:
            wait_together(library)
            assert library.live() == 0

    for library in (first, second):
        # Every library has the list functions, but not every library returns a list.
        if not any(parameter.type.endswith("_list**") for parameters in library.functions.values() for parameter in parameters):
            library.succeeded |= {name for name in library.functions if name.startswith("list_")}
        never = {f"{library.prefix}_{name}" for name in library.functions.keys() - library.succeeded}
        intended = {name for name in ALWAYS_FAIL if name.startswith(library.prefix + "_")}
        assert never == intended, f"These never succeeded, or do now: {sorted(never ^ intended)}"
    print(f"{len(first.functions)} functions, {calls} calls")


main()
