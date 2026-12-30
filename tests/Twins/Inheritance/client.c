#include "inh.h"
#include "check.h"

int main(void) {
    inh_dog *dog = NULL;
    inh_puppy *puppy = NULL;
    inh_animal *animals[2] = {NULL, NULL};
    inh_overloads *overloads = NULL;
    inh_ticket *ticket = NULL;
    inh_spot *spot = NULL;
    inh_bench *bench = NULL;
    inh_bench_leg *leg = NULL, *again = NULL;
    inh_map *north = NULL;
    inh_south_map *south = NULL;
    inh_path *path = NULL;
    inh_int_box *number_box = NULL;
    inh_text_box *text_box = NULL;
    inh_buffer text = {NULL, 0};
    int32_t number = 0;
    bool same = false;

    /* A handle works wherever its base type or interface does. */
    OK(inh_dog_new("Rex", 3, &dog, NULL));
    OK(inh_puppy_new("Pip", 3, &puppy, NULL));
    OK(inh_animal_get_name((inh_animal *)dog, &text, NULL));
    TEXT(inh, text, "Rex");
    OK(inh_animal_sound((inh_animal *)dog, 2, &text, NULL));
    TEXT(inh, text, "woof woof");
    OK(inh_animal_sound((inh_animal *)puppy, 2, &text, NULL));
    TEXT(inh, text, "yip");
    OK(inh_animal_get_legs((inh_animal *)puppy, &number, NULL));
    CHECK(number == 3);
    /* The same object answers as an animal and as a dog. */
    OK(inh_animal_kind((inh_animal *)puppy, &text, NULL));
    TEXT(inh, text, "animal");
    OK(inh_dog_kind((inh_dog *)puppy, &text, NULL));
    TEXT(inh, text, "dog");
    OK(inh_i_feeds_feed((inh_i_feeds *)dog, 2, &number, NULL));
    CHECK(number == 2);
    animals[0] = (inh_animal *)dog;
    animals[1] = (inh_animal *)puppy;
    OK(inh_feed_all(animals, 2, 3, &number, NULL));
    CHECK(number == 5 + 3);
    OK(inh_free(dog, NULL));
    OK(inh_free(puppy, NULL));

    OK(inh_overloads_new_with_text("tea", 3, &overloads, NULL));
    OK(inh_overloads_get_made(overloads, &text, NULL));
    TEXT(inh, text, "text tea");
    OK(inh_overloads_open_int32(overloads, 1, &text, NULL));
    TEXT(inh, text, "int 1");
    OK(inh_overloads_open_string(overloads, "1", 1, &text, NULL));
    TEXT(inh, text, "string 1");
    OK(inh_overloads_open_int64(overloads, 1, true, &text, NULL));
    TEXT(inh, text, "long 1 fast");
    OK(inh_overloads_open_with_number_fast(overloads, 1, false, &text, NULL));
    TEXT(inh, text, "int 1 slow");
    OK(inh_overloads_close(overloads, &text, NULL));
    TEXT(inh, text, "none");
    OK(inh_overloads_close_with_reason(overloads, "rain", 4, &text, NULL));
    TEXT(inh, text, "rain");
    OK(inh_free(overloads, NULL));

    OK(inh_ticket_new("Ada", 3, 6, &ticket, NULL));
    OK(inh_ticket_get_doubled(ticket, &number, NULL));
    CHECK(number == 12);
    OK(inh_free(ticket, NULL));
    OK(inh_spot_new(-3, 4, &spot, NULL));
    OK(inh_spot_get_distance(spot, &number, NULL));
    CHECK(number == 7);
    OK(inh_free(spot, NULL));

    OK(inh_bench_new(&bench, NULL));
    OK(inh_bench_get_first(bench, &leg, NULL));
    OK(inh_bench_leg_set_length(leg, 55, NULL));
    OK(inh_bench_get_first(bench, &again, NULL));
    OK(inh_bench_leg_get_length(again, &number, NULL));
    CHECK(number == 55 && leg != again);
    OK(inh_free(leg, NULL));
    OK(inh_free(again, NULL));
    OK(inh_free(bench, NULL));

    OK(inh_map_new(&north, NULL));
    OK(inh_south_map_new(&south, NULL));
    OK(inh_map_get_side(north, &text, NULL));
    TEXT(inh, text, "north");
    OK(inh_south_map_get_side(south, &text, NULL));
    TEXT(inh, text, "south");
    OK(inh_free(north, NULL));
    OK(inh_free(south, NULL));
    OK(inh_path_new(&path, NULL));
    OK(inh_path_get_length(path, &number, NULL));
    CHECK(number == 12);
    OK(inh_free(path, NULL));

    OK(inh_int_box_new(8, &number_box, NULL));
    OK(inh_int_box_same(number_box, 8, &same, NULL));
    CHECK(same);
    OK(inh_text_box_new("jam", 3, &text_box, NULL));
    OK(inh_text_box_get_value(text_box, &text, NULL));
    TEXT(inh, text, "jam");
    CHECK(inh_int_box_get_value((inh_int_box *)text_box, &number, NULL) == INH_STATUS_INVALID_HANDLE);
    OK(inh_free(number_box, NULL));
    OK(inh_free(text_box, NULL));

    FINISH(inh);
}
