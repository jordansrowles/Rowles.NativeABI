#include "cbk.h"
#include "check.h"

typedef struct { int32_t calls, last, stop; double sum; cbk_pace pace; } trip;

static bool visit(void *context, int32_t post, double distance, cbk_pace pace) {
    trip *made = (trip *)context;
    made->calls++;
    made->last = post;
    made->sum += distance;
    made->pace = pace;
    return post != made->stop;
}

static void step(void *context, int32_t post) { *(int32_t *)context += post; }

int main(void) {
    cbk_walker *walker = NULL;
    cbk_cancel *cancel = NULL;
    trip made = {0, 0, 3, 0, CBK_PACE_SLOW};
    int32_t visited = -1, total = 0, reached = -1;
    bool rested = false;

    OK(cbk_walker_new(6, &walker, NULL));
    OK(cbk_walker_set_pace(walker, CBK_PACE_FAST, NULL));
    OK(cbk_walker_visit(walker, 1, visit, &made, &visited, NULL));
    CHECK(visited == 3 && made.calls == 3 && made.last == 3 && made.sum == 3.0 && made.pace == CBK_PACE_FAST);
    CHECK(cbk_walker_visit(walker, 0, NULL, NULL, &visited, NULL) == CBK_STATUS_INVALID_ARGUMENT);
    CHECK(cbk_walker_visit(walker, -1, visit, &made, &visited, NULL) == CBK_STATUS_INVALID_ARGUMENT);
    CHECK(visited == 3 && made.calls == 3);

    /* Progress is stored even when the call fails. */
    CHECK(cbk_walker_walk(walker, 4, step, &total, &reached, NULL) == CBK_STATUS_INVALID_STATE);
    CHECK(reached == 4 && total == 0 + 1 + 2 + 3);
    OK(cbk_walker_walk(walker, 99, step, &total, &reached, NULL));
    CHECK(reached == 6);

    OK(cbk_walker_rest(walker, 1000, NULL, &rested, NULL));
    CHECK(rested);
    OK(cbk_cancel_new(&cancel, NULL));
    OK(cbk_walker_rest(walker, 1000, cancel, &rested, NULL));
    OK(cbk_cancel_trigger(cancel, NULL));
    CHECK(cbk_walker_rest(walker, 60000000, cancel, &rested, NULL) == CBK_STATUS_CANCELLED);

    OK(cbk_free(cancel, NULL));
    OK(cbk_free(walker, NULL));
    FINISH(cbk);
}
