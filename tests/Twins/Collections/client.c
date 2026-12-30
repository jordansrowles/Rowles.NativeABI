#include "col.h"
#include "check.h"

/* Reads a list of three numbers one at a time, then all at once. */
#define ROW(function, kind, type, first) do { \
        type one = 0, all[3] = {0, 0, 0}; \
        size_t copied = 0; \
        OK(col_rows_##function(3, &list, NULL)); \
        OK(col_list_get_##kind(list, 0, &one, NULL)); \
        OK(col_list_copy_##kind(list, all, 3, &copied, NULL)); \
        CHECK(copied == 3 && one == (type)(first) && all[0] == one && all[2] == (type)((first) * 3)); \
        OK(col_free(list, NULL)); \
    } while (0)

static void count_is(col_list *list, int32_t expected) {
    int32_t count = -1;
    OK(col_list_count(list, &count, NULL));
    CHECK(count == expected);
}

int main(void) {
    const int32_t numbers[] = {3, 1, 2};
    const int64_t large[] = {1, 2};
    const col_str names[] = {{"oak", 3}, {"ash", 3}, {"oak", 3}};
    const col_season seasons[] = {COL_SEASON_SPRING, COL_SEASON_WINTER};
    int32_t copy[3] = {9, 9, 9}, squares[4] = {0, 0, 0, 0}, number = 0;
    double half = 0;
    size_t written = 77;
    uint16_t letter = 0;
    bool flag = true;
    col_lists *lists = NULL;
    col_list *list = NULL, *lengths = NULL;
    col_tree *trees[2] = {NULL, NULL}, *tallest = NULL;
    col_buffer text = {NULL, 0};

    OK(col_lists_new(&lists, NULL));
    OK(col_lists_sum(lists, numbers, 3, &number, NULL));
    CHECK(number == 6);
    OK(col_lists_sum(lists, NULL, 0, &number, NULL));
    CHECK(number == 0);
    CHECK(col_lists_sum(lists, NULL, 3, &number, NULL) == COL_STATUS_INVALID_ARGUMENT);

    OK(col_lists_sorted(lists, numbers, 3, &list, NULL));
    count_is(list, 3);
    CHECK(col_list_copy_int(list, copy, 2, &written, NULL) == COL_STATUS_INVALID_ARGUMENT);
    CHECK(written == 77 && copy[0] == 9);
    OK(col_list_copy_int(list, copy, 3, &written, NULL));
    CHECK(written == 3 && copy[0] == 1 && copy[1] == 2 && copy[2] == 3);
    CHECK(col_list_get_int(list, 3, &number, NULL) == COL_STATUS_INVALID_ARGUMENT);
    CHECK(col_list_get_string(list, 0, &text, NULL) == COL_STATUS_INVALID_ARGUMENT);
    OK(col_free(list, NULL));

    OK(col_lists_halves(lists, numbers, 3, &list, NULL));
    OK(col_list_get_double(list, 0, &half, NULL));
    CHECK(half == 1.5);
    OK(col_free(list, NULL));

    OK(col_lists_upper(lists, names, 3, &list, NULL));
    OK(col_list_get_string(list, 1, &text, NULL));
    TEXT(col, text, "ASH");
    OK(col_free(list, NULL));
    OK(col_lists_unique(lists, names, 3, &list, NULL));
    count_is(list, 2);
    OK(col_free(list, NULL));
    OK(col_lists_remember(lists, large, 2, &number, NULL));
    CHECK(number == 2);

    OK(col_lists_maybe(lists, NULL, 0, &list, NULL));
    CHECK(list == NULL);
    OK(col_lists_maybe(lists, numbers, 0, &list, NULL));
    count_is(list, 0);
    OK(col_free(list, NULL));

    OK(col_lists_fill(lists, squares, 4, NULL));
    CHECK(squares[3] == 9);
    OK(col_lists_next(lists, seasons, 2, &list, NULL));
    OK(col_list_get_int(list, 1, &number, NULL));
    CHECK(number == COL_SEASON_SPRING);
    OK(col_free(list, NULL));
    OK(col_lists_flags(lists, 2, &list, NULL));
    OK(col_list_get_bool(list, 1, &flag, NULL));
    CHECK(!flag);
    OK(col_free(list, NULL));
    OK(col_lists_letters(lists, "tea", 3, &list, NULL));
    OK(col_list_get_char(list, 2, &letter, NULL));
    CHECK(letter == 'a');
    OK(col_free(list, NULL));

    OK(col_tree_new("oak", 3, 20.5, &trees[0], NULL));
    OK(col_tree_new("ash", 3, 30, &trees[1], NULL));
    OK(col_lists_tallest(lists, trees, 2, 1, &list, NULL));
    count_is(list, 1);
    OK(col_list_get_object(list, 0, (col_object **)&tallest, NULL));
    OK(col_tree_get_name(tallest, &text, NULL));
    TEXT(col, text, "ash");
    OK(col_free(tallest, NULL));
    OK(col_free(list, NULL));
    OK(col_free(trees[0], NULL));
    CHECK(col_lists_tallest(lists, trees, 2, 1, &list, NULL) == COL_STATUS_INVALID_HANDLE);
    OK(col_free(trees[1], NULL));
    OK(col_lists_try_split(lists, "oak and ash", COL_NTS, &list, &lengths, &flag, NULL));
    count_is(list, 3);
    OK(col_list_get_string(list, 1, &text, NULL));
    TEXT(col, text, "and");
    OK(col_list_get_int(lengths, 2, &number, NULL));
    CHECK(flag && number == 3);
    OK(col_free(lengths, NULL));
    OK(col_free(list, NULL));

    OK(col_free(lists, NULL));

    ROW(bytes, byte, uint8_t, 1);
    ROW(small_numbers, sbyte, int8_t, -1);
    ROW(shorts, short, int16_t, -1);
    ROW(unsigned_shorts, ushort, uint16_t, 1);
    ROW(unsigned_numbers, uint, uint32_t, 1);
    ROW(large_numbers, long, int64_t, -1);
    ROW(unsigned_large_numbers, ulong, uint64_t, 1);
    ROW(shares, float, float, 0.5f);
    ROW(sizes, nuint, size_t, 1);

    FINISH(col);
}
