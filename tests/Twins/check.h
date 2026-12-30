/* What the clients share. Each client is compiled as C11 and as C++17. */
#ifndef TWIN_CHECK_H
#define TWIN_CHECK_H

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int checks;

#define CHECK(condition) do { \
        checks++; \
        if (!(condition)) { fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #condition); exit(1); } \
    } while (0)

/* Every function returns a status, and zero means success. */
#define OK(call) CHECK((call) == 0)

/* Compares text with a literal, which may contain zero bytes, and frees it. */
#define TEXT(prefix, buffer, literal) do { \
        CHECK((buffer).len == sizeof(literal) - 1); \
        CHECK(memcmp((buffer).data, literal, sizeof(literal) - 1) == 0); \
        OK(prefix##_buffer_free(&(buffer), NULL)); \
    } while (0)

/* A client frees everything it was given. */
#define FINISH(prefix) do { \
        int32_t live = -1; \
        OK(prefix##_live_handles(&live, NULL)); \
        CHECK(live == 0); \
        printf("%d checks passed\n", checks); \
        return 0; \
    } while (0)

#endif
