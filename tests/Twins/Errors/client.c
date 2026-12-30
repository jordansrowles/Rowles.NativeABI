#include "err.h"
#include "check.h"

static void fails(err_failure failure, int32_t expected) {
    err_error *error = NULL;
    err_status status = ERR_STATUS_OK;
    err_buffer text = {NULL, 0};
    CHECK(err_fail(failure, "too much tea \xE2\x98\x95", ERR_NTS, &error) == expected);
    CHECK(error != NULL);
    OK(err_error_status(error, &status, NULL));
    CHECK(status == expected);
    OK(err_error_message(error, &text, NULL));
    CHECK(text.len >= 16 && memcmp(text.data, "too much tea \xE2\x98\x95", 16) == 0);
    OK(err_buffer_free(&text, NULL));
    CHECK(text.data == NULL && text.len == 0);
    OK(err_buffer_free(&text, NULL));
    OK(err_error_detail(error, &text, NULL));
    CHECK(text.len > 16);
    OK(err_buffer_free(&text, NULL));
    OK(err_free(error, NULL));
    /* The error is optional. */
    CHECK(err_fail(failure, "tea", 3, NULL) == expected);
}

int main(void) {
    int32_t root = -1;
    err_error *error = NULL;

    fails(ERR_FAILURE_ARGUMENT, ERR_STATUS_INVALID_ARGUMENT);
    fails(ERR_FAILURE_NULL, ERR_STATUS_INVALID_ARGUMENT);
    fails(ERR_FAILURE_RANGE, ERR_STATUS_INVALID_ARGUMENT);
    fails(ERR_FAILURE_OVERFLOW, ERR_STATUS_INVALID_ARGUMENT);
    fails(ERR_FAILURE_FORMAT, ERR_STATUS_INVALID_ARGUMENT);
    fails(ERR_FAILURE_INDEX, ERR_STATUS_INVALID_ARGUMENT);
    fails(ERR_FAILURE_MISSING, ERR_STATUS_NOT_FOUND);
    fails(ERR_FAILURE_NO_FOLDER, ERR_STATUS_NOT_FOUND);
    fails(ERR_FAILURE_NO_KEY, ERR_STATUS_NOT_FOUND);
    fails(ERR_FAILURE_DATA, ERR_STATUS_CORRUPT);
    fails(ERR_FAILURE_IO, ERR_STATUS_IO);
    fails(ERR_FAILURE_ACCESS, ERR_STATUS_IO);
    fails(ERR_FAILURE_STATE, ERR_STATUS_INVALID_STATE);
    fails(ERR_FAILURE_CLOSED, ERR_STATUS_CLOSED);
    fails(ERR_FAILURE_UNSUPPORTED, ERR_STATUS_UNSUPPORTED);
    fails(ERR_FAILURE_TIMEOUT, ERR_STATUS_TIMEOUT);
    fails(ERR_FAILURE_CANCELLED, ERR_STATUS_CANCELLED);
    fails(ERR_FAILURE_MEMORY, ERR_STATUS_OUT_OF_MEMORY);
    fails(ERR_FAILURE_UNKNOWN, ERR_STATUS_INTERNAL);
    fails(ERR_FAILURE_PARK, ERR_STATUS_PARK);
    fails(ERR_FAILURE_SHUT, ERR_STATUS_SHUT);
    fails(ERR_FAILURE_GONE, ERR_STATUS_SHUT);
    CHECK(ERR_STATUS_PARK == 100 && ERR_STATUS_SHUT == 101);

    /* A failure stores no result, and a success clears the error. */
    CHECK(err_root(-4, &root, &error) == ERR_STATUS_INVALID_ARGUMENT);
    CHECK(root == -1);
    OK(err_free(error, NULL));
    OK(err_root(49, &root, &error));
    CHECK(root == 7 && error == NULL);

    FINISH(err);
}
