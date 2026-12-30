#include "mem.h"
#include "check.h"
#include <float.h>

/* Constants work wherever C needs a value that it knows while compiling. */
static int32_t beds[MEM_LIMITS_MOST_BEDS];
static const char motto[] = MEM_LIMITS_MOTTO;
#if MEM_LIMITS_MOST_BEDS != 12 || MEM_LIMITS_COLDEST >= 0 || MEM_LIMITS_WIDEST < 5
#error "The preprocessor cannot use the constants."
#endif

static void done(mem_operation *work) {
    bool ready = false;
    OK(mem_operation_wait(work, 60000, &ready, NULL));
    CHECK(ready);
}

int main(void) {
    mem_garden *garden = NULL, *copy = NULL, *more = NULL, *next = NULL;
    mem_plant *plant = NULL;
    mem_tree *tree = NULL;
    mem_pump *pump = NULL;
    mem_operation *work = NULL;
    mem_buffer text;
    mem_soil soil = MEM_SOIL_SAND;
    /* The struct has a field for each octet. */
    mem_guid id = {1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16}, same;
    int32_t number = 0, benches = 0;
    int64_t time = 1500, twice = 0;
    bool yes = false, some = false;

    CHECK(sizeof beds == 12 * sizeof(int32_t));
    CHECK(MEM_LIMITS_DEEPEST == INT64_MIN && MEM_LIMITS_WIDEST == UINT64_MAX && MEM_LIMITS_PATHS == 200 && MEM_LIMITS_COLDEST == -128);
    CHECK(MEM_LIMITS_FENCED && MEM_LIMITS_MARKER == 0xE9 && MEM_LIMITS_USUAL == MEM_SOIL_SAND);
    CHECK(MEM_LIMITS_SLOPE / 2 == 0.5 && MEM_LIMITS_TINY > 0 && MEM_LIMITS_TINY < DBL_MIN && MEM_LIMITS_SHADE == 0.1f);
    CHECK(strcmp(motto, "Dig \"deep\"\\ ?" "?/ \xC2\xA3" "5") == 0 && sizeof MEM_LIMITS_NOTHING == 1);

    /* Fields. */
    OK(mem_garden_new(1759, &garden, NULL));
    OK(mem_garden_get_opened(garden, &number, NULL));
    CHECK(number == 1759);
    OK(mem_garden_set_benches(garden, 3, NULL));
    OK(mem_garden_get_benches(garden, &benches, NULL));
    CHECK(benches == 3);
    OK(mem_garden_get_ground(garden, &soil, NULL));
    CHECK(soil == MEM_SOIL_CLAY);
    OK(mem_garden_set_ground(garden, MEM_LIMITS_USUAL, NULL));
    OK(mem_garden_get_ground(garden, &soil, NULL));
    CHECK(soil == MEM_SOIL_SAND);
    CHECK(mem_garden_set_ground(garden, 7, NULL) == MEM_STATUS_INVALID_ARGUMENT);
    OK(mem_garden_get_sign(garden, &text, NULL));
    CHECK(text.data == NULL);
    OK(mem_garden_set_sign(garden, "Open", 4, NULL));
    OK(mem_garden_get_sign(garden, &text, NULL));
    TEXT(mem, text, "Open");
    OK(mem_garden_set_sign(garden, NULL, 0, NULL));
    CHECK(mem_garden_set_town(NULL, 0, NULL) == MEM_STATUS_INVALID_ARGUMENT);
    OK(mem_garden_set_town("Bath", MEM_NTS, NULL));
    OK(mem_garden_get_town(&text, NULL));
    TEXT(mem, text, "Bath");
    OK(mem_garden_set_id(garden, &id, NULL));
    OK(mem_garden_get_id(garden, &same, NULL));
    CHECK(memcmp(&id, &same, sizeof id) == 0);
    OK(mem_garden_set_visitors(41, NULL));
    OK(mem_garden_get_visitors(&number, NULL));
    CHECK(number == 41);

    /* Indexers. */
    OK(mem_garden_set_item(garden, 11, 5, NULL));
    OK(mem_garden_get_item(garden, 11, &number, NULL));
    CHECK(number == 5);
    CHECK(mem_garden_get_item(garden, MEM_LIMITS_MOST_BEDS, &number, NULL) != MEM_STATUS_OK && number == 5);
    OK(mem_garden_set_item_with_plant_value(garden, "rose", 4, 9, NULL));
    OK(mem_garden_get_item_with_plant(garden, "rose", 4, &number, NULL));
    CHECK(number == 9);

    /* Members that every .NET object has. */
    OK(mem_garden_to_string(garden, &text, NULL));
    TEXT(mem, text, "Garden of 1759 with 3 benches");
    OK(mem_garden_to_string_with_format(garden, "D6", 2, &text, NULL));
    TEXT(mem, text, "001759");
    OK(mem_garden_get_hash_code(garden, &number, NULL));
    CHECK(number == 1759);
    OK(mem_garden_new_copy(garden, &copy, NULL));
    OK(mem_garden_equals(garden, copy, &yes, NULL));
    CHECK(yes);
    OK(mem_garden_equals_with_obj(garden, (mem_object *)copy, &yes, NULL));
    CHECK(yes);
    OK(mem_garden_equals(garden, NULL, &yes, NULL));
    CHECK(!yes);
    OK(mem_garden_deconstruct(garden, &number, &benches, NULL));
    CHECK(number == 1759 && benches == 3);

    /* Operators. */
    OK(mem_garden_op_addition(garden, 4, &more, NULL));
    OK(mem_garden_get_benches(more, &benches, NULL));
    CHECK(benches == 7);
    OK(mem_garden_op_equality(garden, copy, &yes, NULL));
    CHECK(yes);
    OK(mem_garden_op_inequality(garden, more, &yes, NULL));
    CHECK(yes);
    OK(mem_garden_from_int32(1800, &next, NULL));
    OK(mem_garden_op_less_than(garden, next, &yes, NULL));
    CHECK(yes);
    OK(mem_garden_op_greater_than(garden, next, &yes, NULL));
    CHECK(!yes);
    OK(mem_garden_op_subtraction(garden, next, &number, NULL));
    CHECK(number == -41);
    OK(mem_garden_op_unary_negation(garden, &number, NULL));
    CHECK(number == -1759);
    OK(mem_garden_op_ones_complement(garden, &number, NULL));
    CHECK(number == ~1759);
    OK(mem_garden_to_int32(next, &number, NULL));
    CHECK(number == 1800);

    /* A field only shows the object that is in it. */
    OK(mem_garden_set_next(garden, next, NULL));
    OK(mem_free(more, NULL));
    OK(mem_garden_get_next(garden, &more, NULL));
    OK(mem_free(more, NULL));
    OK(mem_garden_get_opened(next, &number, NULL));
    CHECK(number == 1800);

    /* Parameters that are results too. */
    OK(mem_garden_try_label(garden, "rose", 4, &text, &number, &some, &yes, NULL));
    CHECK(yes && some && number == 9);
    TEXT(mem, text, "ROSE");
    OK(mem_garden_try_label(garden, "oak", 3, &text, &number, &some, &yes, NULL));
    CHECK(!yes && !some && text.data == NULL);
    OK(mem_garden_try_next(garden, &more, &yes, NULL));
    CHECK(yes && more != NULL);
    OK(mem_free(more, NULL));
    OK(mem_garden_try_next(next, &more, &yes, NULL));
    CHECK(!yes && more == NULL);
    OK(mem_garden_plan(garden, &same, &time, NULL));
    CHECK(time == INT64_C(28800000000) && memcmp(&id, &same, sizeof id) == 0);
    /* Nothing is stored if the call fails, or if there is no room for one of the results. */
    more = garden;
    CHECK(mem_garden_replant(garden, &more, &number, NULL) == MEM_STATUS_INVALID_STATE && more == garden);
    CHECK(mem_garden_try_label(garden, "rose", 4, NULL, &number, &some, &yes, NULL) == MEM_STATUS_INVALID_ARGUMENT);
    time = 1500;

    /* Spans of text, and values that can be missing. */
    OK(mem_garden_count_words("one two three", MEM_NTS, &number, NULL));
    CHECK(number == 3);
    CHECK(mem_garden_count_words("\xff", 1, &number, NULL) == MEM_STATUS_INVALID_ARGUMENT);
    OK(mem_garden_double(&time, &twice, &yes, NULL));
    CHECK(yes && twice == 3000);
    OK(mem_garden_double(NULL, &twice, &yes, NULL));
    CHECK(!yes);
    OK(mem_garden_same(&id, &same, &yes, NULL));
    CHECK(yes && memcmp(&id, &same, sizeof id) == 0);
    OK(mem_garden_same(NULL, &same, &yes, NULL));
    CHECK(!yes);

    /* A derived type answers through the function of its base type. */
    OK(mem_plant_new("Fern", 4, &plant, NULL));
    OK(mem_tree_new("Oak", 3, &tree, NULL));
    OK(mem_plant_to_string(plant, &text, NULL));
    TEXT(mem, text, "Plant Fern");
    OK(mem_plant_to_string((mem_plant *)tree, &text, NULL));
    TEXT(mem, text, "Tree Oak");
    OK(mem_plant_get_height((mem_plant *)tree, &number, NULL));
    CHECK(number == 30);

    /* Methods that return a Task or a ValueTask. */
    OK(mem_pump_new(&pump, NULL));
    OK(mem_pump_fill_start(pump, 5, NULL, &work, NULL));
    done(work);
    OK(mem_pump_fill_finish(work, &number, NULL));
    CHECK(number == 5);
    OK(mem_free(work, NULL));
    OK(mem_pump_name_start(pump, &work, NULL));
    done(work);
    OK(mem_pump_name_finish(work, &text, NULL));
    TEXT(mem, text, "Pump");
    OK(mem_free(work, NULL));
    OK(mem_pump_drain_start(pump, &work, NULL));
    OK(mem_free(pump, NULL));
    done(work);
    CHECK(mem_pump_rest_finish(work, NULL) == MEM_STATUS_INVALID_HANDLE);
    OK(mem_pump_drain_finish(work, NULL));
    OK(mem_free(work, NULL));
    OK(mem_pump_rest_start(&work, NULL));
    done(work);
    OK(mem_pump_rest_finish(work, NULL));
    OK(mem_free(work, NULL));

    OK(mem_free(tree, NULL));
    OK(mem_free(plant, NULL));
    OK(mem_free(next, NULL));
    OK(mem_free(copy, NULL));
    OK(mem_free(garden, NULL));
    FINISH(mem);
}
