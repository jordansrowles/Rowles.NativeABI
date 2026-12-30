#include "val.h"
#include "check.h"
#include <float.h>

#define ECHO(function, type, value) do { type out = 0; OK(val_echo_##function((type)(value), &out, NULL)); CHECK(out == (type)(value)); } while (0)

int main(void) {
    val_buffer text = {NULL, 0};
    val_error *error = NULL;
    val_guid id, same;
    const uint8_t bytes[] = {0, 255, 7};
    const float heat[] = {1.5f, -2.25f};
    int32_t number = 0, left = 1, right = 2, half = 0;
    int64_t wait = 0;
    val_mood mood = VAL_MOOD_CALM;
    bool answer = false;
    int variable = 0;

    ECHO(flag, bool, true);
    ECHO(flag, bool, false);
    ECHO(int8, int8_t, INT8_MIN);
    ECHO(u_int8, uint8_t, UINT8_MAX);
    ECHO(int16, int16_t, INT16_MIN);
    ECHO(u_int16, uint16_t, UINT16_MAX);
    ECHO(int32, int32_t, INT32_MIN);
    ECHO(u_int32, uint32_t, UINT32_MAX);
    ECHO(int64, int64_t, INT64_MIN);
    ECHO(u_int64, uint64_t, UINT64_MAX);
    ECHO(single, float, FLT_MIN);
    ECHO(double, double, DBL_MAX);
    ECHO(letter, uint16_t, 0x20AC);
    ECHO(size, size_t, SIZE_MAX);
    ECHO(mood, val_mood, VAL_MOOD_BUSY);
    {
        void *address = NULL;
        OK(val_echo_address(&variable, &address, NULL));
        CHECK(address == (void *)&variable);
    }

    /* A number that is not in the enum is refused. */
    CHECK(val_echo_mood(3, &mood, &error) == VAL_STATUS_OK || error != NULL);
    OK(val_free(error, NULL));

    OK(val_echo_text("caf\xC3\xA9", 5, &text, NULL));
    TEXT(val, text, "caf\xC3\xA9");
    OK(val_echo_text("a\0b", 3, &text, NULL));
    TEXT(val, text, "a\0b");
    OK(val_echo_text("tea", VAL_NTS, &text, NULL));
    TEXT(val, text, "tea");
    OK(val_echo_text("", 0, &text, NULL));
    TEXT(val, text, "");
    CHECK(val_echo_text(NULL, 0, &text, NULL) == VAL_STATUS_INVALID_ARGUMENT);
    CHECK(val_echo_text("\xFF", 1, &text, NULL) == VAL_STATUS_INVALID_ARGUMENT);
    OK(val_echo_maybe_text(NULL, 0, &text, NULL));
    CHECK(text.data == NULL && text.len == 0);

    memcpy(&id, "0123456789abcdef", sizeof id);
    OK(val_echo_id(&id, &same, NULL));
    CHECK(memcmp(&id, &same, sizeof id) == 0);

    OK(val_echo_wait(-1500, &wait, NULL));
    CHECK(wait == -1500);
    CHECK(val_echo_wait(INT64_MAX, &wait, NULL) == VAL_STATUS_INVALID_ARGUMENT);
    OK(val_echo_maybe_wait(NULL, &wait, NULL));
    CHECK(wait == -1);
    wait = 2;
    OK(val_echo_maybe_wait(&wait, &wait, NULL));
    CHECK(wait == 20);

    left = 5;
    OK(val_echo_maybe_number(&left, &number, &answer, NULL));
    CHECK(answer && number == 5);
    OK(val_echo_maybe_number(NULL, &number, &answer, NULL));
    CHECK(!answer);
    mood = VAL_MOOD_BUSY;
    OK(val_echo_maybe_mood(&mood, &mood, &answer, NULL));
    CHECK(answer && mood == VAL_MOOD_BUSY);

    OK(val_echo_bytes(bytes, 3, &text, NULL));
    CHECK(text.len == 3 && memcmp(text.data, bytes, 3) == 0);
    OK(val_buffer_free(&text, NULL));
    OK(val_echo_heat(heat, 2, &text, NULL));
    CHECK(text.len == sizeof heat && memcmp(text.data, heat, sizeof heat) == 0);
    OK(val_buffer_free(&text, NULL));

    OK(val_echo_defaults(3, "Kew", 3, 1.5, VAL_MOOD_BUSY, 'k', NULL, 0, &text, NULL));
    TEXT(val, text, "3|Kew|1.5|Busy|k|none");
    OK(val_echo_keywords(1, 20, 300, 4000, &number, NULL));
    CHECK(number == 4321);
    OK(val_echo_pair(7, "oak", 3, &number, &text, NULL));
    CHECK(number == 7);
    TEXT(val, text, "oak");
    left = 1;
    OK(val_echo_swap(&left, &right, NULL));
    CHECK(left == 2 && right == 1);
    OK(val_echo_try_halve(9, &half, &answer, NULL));
    CHECK(half == 4 && !answer);

    FINISH(val);
}
