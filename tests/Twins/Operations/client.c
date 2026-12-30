#include "ops.h"
#include "check.h"
#include <time.h>

/* Waits for something that no handle is left for. */
static void ponds(int32_t expected) {
    int32_t open = -1;
    time_t start = time(NULL);
    /* Not counted, because the number of times is different in every run. */
    while (open != expected && time(NULL) - start < 60)
        if (ops_pond_get_open(&open, NULL) != 0) exit(1);
    CHECK(open == expected);
}

static bool ready(ops_operation *operation, uint32_t timeout) {
    bool done = false;
    OK(ops_operation_wait(operation, timeout, &done, NULL));
    return done;
}

/* The work must start, and be done at once. */
static int32_t end(ops_ending ending) {
    ops_operation *operation = NULL;
    int32_t status;
    OK(ops_end_start(ending, &operation, NULL));
    CHECK(ready(operation, 0));
    status = ops_end_finish(operation, NULL);
    CHECK(ops_end_finish(operation, NULL) == OPS_STATUS_INVALID_STATE);
    CHECK(ready(operation, 0));
    OK(ops_free(operation, NULL));
    return status;
}

int main(void) {
    ops_operation *operation = NULL, *ducks = NULL, *geese = NULL;
    ops_pond *pond = NULL;
    ops_cancel *cancel = NULL;
    ops_error *error = NULL;
    ops_buffer text = {NULL, 0};
    char name[] = "Top", words[] = "lilies";
    int32_t count = -1;
    double depth = -1;
    int64_t rest = -1;
    bool known = false;

    /* The first call into the library starts .NET, and here that call starts an operation as well. */
    OK(ops_count_geese_start(21, &geese, NULL));
    CHECK(ready(geese, 60000));
    OK(ops_count_geese_finish(geese, &count, NULL));
    CHECK(count == 42);
    OK(ops_free(geese, NULL));
    count = -1;

    /* An operation keeps its own copy of the text, and the pond. */
    OK(ops_valve_shut(NULL));
    OK(ops_pond_new(name, 3, &pond, NULL));
    OK(ops_cancel_new(&cancel, NULL));
    CHECK(ops_describe_start(pond, words, 6, cancel, NULL, NULL) == OPS_STATUS_INVALID_ARGUMENT);
    CHECK(ops_describe_start(NULL, words, 6, cancel, &operation, NULL) == OPS_STATUS_INVALID_ARGUMENT);
    CHECK(ops_describe_start(pond, "\xff", 1, cancel, &operation, NULL) == OPS_STATUS_INVALID_ARGUMENT && operation == NULL);
    OK(ops_describe_start(pond, words, 6, cancel, &operation, NULL));
    memset(name, 'x', 3);
    memset(words, 'x', 6);
    OK(ops_free(pond, NULL));
    OK(ops_free(cancel, NULL));
    CHECK(!ready(operation, 0));
    CHECK(!ready(operation, 5));
    CHECK(ops_describe_finish(operation, &text, NULL) == OPS_STATUS_INVALID_STATE && text.data == NULL);
    ponds(1);
    OK(ops_valve_open(NULL));
    CHECK(ready(operation, UINT32_MAX));
    ponds(0);
    CHECK(ops_describe_finish(operation, NULL, NULL) == OPS_STATUS_INVALID_ARGUMENT);
    CHECK(ops_insist_finish(operation, &text, NULL) == OPS_STATUS_INVALID_HANDLE);
    OK(ops_describe_finish(operation, &text, NULL));
    TEXT(ops, text, "Top: lilies");
    OK(ops_free(operation, NULL));
    CHECK(ops_free(operation, NULL) == OPS_STATUS_INVALID_HANDLE);

    /* Nobody waits for this one. It is cancelled, takes no notice, and fails after its handles are gone. */
    OK(ops_valve_shut(NULL));
    OK(ops_pond_new("Low", OPS_NTS, &pond, NULL));
    OK(ops_cancel_new(&cancel, NULL));
    OK(ops_insist_start(pond, "reeds", 5, cancel, &operation, NULL));
    OK(ops_cancel_trigger(cancel, NULL));
    CHECK(!ready(operation, 0));
    OK(ops_free(operation, NULL));
    OK(ops_free(cancel, NULL));
    OK(ops_free(pond, NULL));
    ponds(1);
    OK(ops_valve_open(NULL));
    ponds(0);

    /* The same again, for somebody who does wait. */
    OK(ops_pond_new("Low", OPS_NTS, &pond, NULL));
    OK(ops_insist_start(pond, "reeds", 5, NULL, &operation, NULL));
    CHECK(ready(operation, 60000));
    CHECK(ops_insist_finish(operation, &text, &error) == OPS_STATUS_IO);
    OK(ops_error_message(error, &text, NULL));
    TEXT(ops, text, "Low: reeds");
    OK(ops_free(error, NULL));
    OK(ops_free(operation, NULL));

    /* This one listens to its signal. */
    OK(ops_valve_shut(NULL));
    OK(ops_cancel_new(&cancel, NULL));
    OK(ops_describe_start(pond, "moss", 4, cancel, &operation, NULL));
    OK(ops_cancel_trigger(cancel, NULL));
    CHECK(ready(operation, 60000));
    CHECK(ops_describe_finish(operation, &text, NULL) == OPS_STATUS_CANCELLED);
    OK(ops_free(operation, NULL));
    OK(ops_free(cancel, NULL));
    OK(ops_valve_open(NULL));

    /* Two operations with the same kind of result cannot be mixed up. */
    OK(ops_count_ducks_start(pond, 7, &ducks, NULL));
    OK(ops_count_geese_start(7, &geese, NULL));
    CHECK(ready(ducks, 60000) && ready(geese, 60000));
    CHECK(ops_count_ducks_finish(geese, &count, NULL) == OPS_STATUS_INVALID_HANDLE);
    CHECK(ops_count_geese_finish(ducks, &count, NULL) == OPS_STATUS_INVALID_HANDLE && count == -1);
    OK(ops_count_ducks_finish(ducks, &count, NULL));
    CHECK(count == 7);
    OK(ops_count_geese_finish(geese, &count, NULL));
    CHECK(count == 14);
    OK(ops_free(ducks, NULL));
    OK(ops_free(geese, NULL));
    OK(ops_count_ducks_start(NULL, 7, &ducks, NULL));
    CHECK(ready(ducks, 60000));
    OK(ops_count_ducks_finish(ducks, &count, NULL));
    CHECK(count == 0);
    OK(ops_free(ducks, NULL));
    OK(ops_free(pond, NULL));

    /* Other results, and results that are missing. */
    OK(ops_find_note_start(true, &operation, NULL));
    CHECK(ready(operation, 0));
    OK(ops_find_note_finish(operation, &text, NULL));
    CHECK(text.data != NULL);
    TEXT(ops, text, "");
    OK(ops_free(operation, NULL));
    OK(ops_find_note_start(false, &operation, NULL));
    OK(ops_find_note_finish(operation, &text, NULL));
    CHECK(text.data == NULL && text.len == 0);
    OK(ops_free(operation, NULL));
    OK(ops_depth_start(true, &operation, NULL));
    CHECK(ready(operation, 60000));
    OK(ops_depth_finish(operation, &depth, &known, NULL));
    CHECK(known && depth == 1.5);
    OK(ops_free(operation, NULL));
    OK(ops_rest_start(1500000, &operation, NULL));
    CHECK(ready(operation, 60000));
    OK(ops_rest_finish(operation, &rest, NULL));
    CHECK(rest == 3000000);
    OK(ops_free(operation, NULL));

    /* A method that fails before it returns a task never starts. After that, the finish function says what happened. */
    operation = NULL;
    CHECK(ops_end_start(OPS_ENDING_THROW, &operation, NULL) == OPS_STATUS_CORRUPT);
    CHECK(ops_end_start(OPS_ENDING_NO_TASK, &operation, NULL) == OPS_STATUS_INVALID_STATE && operation == NULL);
    CHECK(end(OPS_ENDING_WELL) == OPS_STATUS_OK);
    CHECK(end(OPS_ENDING_FAULT) == OPS_STATUS_IO);
    CHECK(end(OPS_ENDING_CANCEL) == OPS_STATUS_CANCELLED);
    CHECK(end(OPS_ENDING_TIME_OUT) == OPS_STATUS_TIMEOUT);

    ponds(0);
    FINISH(ops);
}
