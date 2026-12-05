CC ?= cc
CFLAGS ?= -std=c11 -O1 -g -Wall -Wextra -Wpedantic -Wconversion -Wsign-conversion -Wshadow -Werror \
          -fsanitize=address,undefined -fno-omit-frame-pointer
CORE := ../src/core
BUILD := build

.PHONY: test clean

test: $(BUILD)/test_core
	$(BUILD)/test_core

$(BUILD)/test_core: test_core.c $(CORE)/lamparray.c $(CORE)/spectrum.c $(CORE)/lamparray.h $(CORE)/spectrum.h
	mkdir -p $(BUILD)
	$(CC) $(CFLAGS) -I$(CORE) -o $@ test_core.c $(CORE)/lamparray.c $(CORE)/spectrum.c

clean:
	rm -rf $(BUILD)
