#include "shp.h"
#include "check.h"

#define ECHO(function, type, value) do { type out = 0; OK(shp_area_echo_##function(value, &out, NULL)); CHECK(out == value); } while (0)

int main(void) {
    shp_point point = {3, -4}, moved = {0, 0};
    const shp_point points[] = {{0, 0}, {10, 20}, {20, 40}};
    shp_mixed mixed, same;
    shp_summary summary;
    shp_area *area = NULL;
    shp_access allowed = SHP_ACCESS_NONE;
    shp_area_ground ground = SHP_AREA_GROUND_GRASS;
    int64_t total = 0;
    int32_t around = 0, corners = 0;
    bool there = false;
    /* A newer program, whose struct has a field that this library does not know. */
    struct { shp_summary known; int64_t extra; } newer;

    ECHO(tiny, shp_tiny, SHP_TINY_LOW);
    ECHO(tiny, shp_tiny, SHP_TINY_HIGH);
    ECHO(small, shp_small, SHP_SMALL_ALL);
    ECHO(medium, shp_medium, SHP_MEDIUM_LOW);
    ECHO(medium_plain, shp_medium_plain, SHP_MEDIUM_PLAIN_ALL);
    ECHO(plain, shp_plain, SHP_PLAIN_ALL);
    ECHO(large, shp_large, SHP_LARGE_LOW);
    ECHO(large_plain, shp_large_plain, SHP_LARGE_PLAIN_ALL);

    OK(shp_point_move(&point, 1, 1, &moved, NULL));
    CHECK(moved.x == 4 && moved.y == -3);
    CHECK(shp_point_move(NULL, 1, 1, &moved, NULL) == SHP_STATUS_INVALID_ARGUMENT);
    OK(shp_points_centre(points, 3, &moved, NULL));
    CHECK(moved.x == 10 && moved.y == 20);
    CHECK(shp_points_centre(points, 0, &moved, NULL) == SHP_STATUS_INVALID_ARGUMENT);

    memset(&mixed, 0, sizeof mixed);
    mixed.tag = 200;
    mixed.total = INT64_MIN;
    mixed.count = -5;
    mixed.share = 0.25;
    OK(shp_mixed_echo(&mixed, &same, NULL));
    CHECK(same.tag == 200 && same.total == INT64_MIN && same.count == -5 && same.share == 0.25);

    OK(shp_area_new(4, 6, &area, NULL));
    OK(shp_area_get_allowed(area, &allowed, NULL));
    CHECK(allowed == SHP_ACCESS_WALK);
    OK(shp_area_set_allowed(area, SHP_ACCESS_WALK | SHP_ACCESS_CYCLE, NULL));
    OK(shp_area_get_allowed(area, &allowed, NULL));
    CHECK(allowed == SHP_ACCESS_BOTH);
    OK(shp_area_set_surface(area, SHP_AREA_GROUND_GRAVEL, NULL));
    OK(shp_area_get_surface(area, &ground, NULL));
    CHECK(ground == SHP_AREA_GROUND_GRAVEL);

    memset(&summary, 0, sizeof summary);
    CHECK(shp_area_summarise(area, &summary, NULL) == SHP_STATUS_INVALID_ARGUMENT);
    summary.struct_size = sizeof summary;
    OK(shp_area_summarise(area, &summary, NULL));
    CHECK(summary.struct_size == sizeof summary && summary.square == 24 && summary.edge == 20);
    OK(shp_summary_total(&summary, &total, NULL));
    CHECK(total == 44);

    memset(&newer, 0, sizeof newer);
    newer.known = summary;
    newer.known.struct_size = sizeof newer;
    OK(shp_summary_total(&newer.known, &total, NULL));
    newer.extra = 1;
    CHECK(shp_summary_total(&newer.known, &total, NULL) != SHP_STATUS_OK);
    /* An older program, whose struct ends before the last field. */
    summary.struct_size = 8;
    OK(shp_summary_total(&summary, &total, NULL));
    CHECK(total == 24);

    /* Members of an extension block are functions like any other. */
    OK(shp_area_extras_around(area, 3, 4, &around, NULL));
    OK(shp_area_extras_get_is_there(area, &there, NULL));
    OK(shp_area_extras_get_corners(&corners, NULL));
    CHECK(around == 14 && there && corners == 4);

    OK(shp_free(area, NULL));
    FINISH(shp);
}
