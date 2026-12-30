#include "hnd.h"
#include "check.h"

static void counts(int32_t parks, int32_t gates, int32_t feeders) {
    int32_t value = -1;
    OK(hnd_counts_get_parks(&value, NULL));
    CHECK(value == parks);
    OK(hnd_counts_get_gates(&value, NULL));
    CHECK(value == gates);
    OK(hnd_counts_get_feeders(&value, NULL));
    CHECK(value == feeders);
}

int main(void) {
    hnd_park *park = NULL;
    hnd_gate *main_gate = NULL, *own_gate = NULL;
    hnd_ticket *dear = NULL, *cheap = NULL, *found = NULL;
    hnd_feeder *feeder = NULL;
    hnd_shed *shed = NULL;
    hnd_object *anything = NULL;
    hnd_error *error = NULL;
    hnd_buffer text = {NULL, 0};
    int32_t price = 0;

    CHECK(hnd_park_new("", 0, &park, NULL) == HND_STATUS_INVALID_ARGUMENT);
    CHECK(park == NULL);
    OK(hnd_park_new("Kew", 3, &park, NULL));
    counts(1, 1, 0);
    OK(hnd_park_set_name(park, "Richmond", 8, NULL));
    OK(hnd_park_get_name(park, &text, NULL));
    TEXT(hnd, text, "Richmond");

    /* The park keeps the main gate, so freeing this handle must not dispose it. */
    OK(hnd_park_get_main_gate(park, &main_gate, NULL));
    OK(hnd_free(main_gate, NULL));
    CHECK(hnd_gate_get_label(main_gate, &text, NULL) == HND_STATUS_INVALID_HANDLE);
    counts(1, 1, 0);

    /* The caller keeps this one. */
    OK(hnd_park_open_gate(park, "side", 4, &own_gate, NULL));
    counts(1, 2, 0);
    OK(hnd_free(own_gate, NULL));
    counts(1, 1, 0);
    CHECK(hnd_free(own_gate, NULL) == HND_STATUS_INVALID_HANDLE);

    OK(hnd_park_sell(park, 12, &dear, NULL));
    OK(hnd_ticket_new(5, &cheap, NULL));
    OK(hnd_park_cheapest(park, dear, cheap, &found, NULL));
    OK(hnd_ticket_get_price(found, &price, NULL));
    CHECK(price == 5);
    OK(hnd_free(found, NULL));
    OK(hnd_park_cheapest(park, NULL, NULL, &found, NULL));
    CHECK(found == NULL);

    /* A handle of another type is refused. */
    CHECK(hnd_ticket_get_price((hnd_ticket *)park, &price, NULL) == HND_STATUS_INVALID_HANDLE);

    OK(hnd_park_get_anything(park, &anything, NULL));
    CHECK(anything == NULL);
    OK(hnd_park_set_anything(park, (hnd_object *)dear, NULL));
    OK(hnd_park_get_anything(park, &anything, NULL));
    OK(hnd_ticket_get_price((hnd_ticket *)anything, &price, NULL));
    CHECK(price == 12);
    OK(hnd_free(anything, NULL));
    OK(hnd_free(dear, NULL));
    OK(hnd_free(cheap, NULL));

    OK(hnd_feeder_new(&feeder, NULL));
    counts(1, 1, 1);
    OK(hnd_free(feeder, NULL));
    counts(1, 1, 0);

    /* The park has a close function of its own, and the general one says so. */
    CHECK(hnd_free(park, &error) == HND_STATUS_INVALID_STATE);
    OK(hnd_error_message(error, &text, NULL));
    CHECK(text.len > 0 && strstr(text.data, "hnd_park_close") != NULL);
    OK(hnd_buffer_free(&text, NULL));
    OK(hnd_free(error, NULL));
    OK(hnd_park_close(park, NULL));
    counts(0, 0, 0);

    /* The shed closes with one of its own methods, which can fail. Then it stays open. */
    OK(hnd_shed_new(&shed, NULL));
    OK(hnd_shed_set_rakes(shed, 2, NULL));
    CHECK(hnd_free(shed, NULL) == HND_STATUS_INVALID_STATE);
    CHECK(hnd_shed_close(shed, NULL) == HND_STATUS_INVALID_STATE);
    OK(hnd_shed_get_rakes(shed, &price, NULL));
    CHECK(price == 2);
    OK(hnd_shed_set_rakes(shed, 0, NULL));
    OK(hnd_shed_close(shed, NULL));
    OK(hnd_counts_get_sheds(&price, NULL));
    CHECK(price == 0);
    CHECK(hnd_shed_close(shed, NULL) == HND_STATUS_INVALID_HANDLE);
    CHECK(hnd_park_close(park, NULL) == HND_STATUS_INVALID_HANDLE);

    FINISH(hnd);
}
