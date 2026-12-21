CC ?= cc
CFLAGS ?= -std=c11 -O1 -g -Wall -Wextra -Wpedantic -Wconversion -Wsign-conversion -Wshadow -Werror \
          -fsanitize=address,undefined -fno-omit-frame-pointer
CORE := ../src/core
BUILD := build

.PHONY: test keyboards clean

# Also checks the lamps made for every keyboard in keyboards/ are the ones in its .lamps file.
test: $(BUILD)/test_core
	$(BUILD)/test_core
	@set -e; for report in keyboards/*.txt; do \
		$(BUILD)/test_core lamps $$report > $(BUILD)/lamps; \
		diff -u $${report%.txt}.lamps $(BUILD)/lamps; \
		echo "$$report: lamps as expected"; \
	done

# Writes the .lamps files afresh: after adding a report, or a change meant to move lamps.
keyboards: $(BUILD)/test_core
	@set -e; for report in keyboards/*.txt; do \
		$(BUILD)/test_core lamps $$report > $(BUILD)/lamps; \
		cp $(BUILD)/lamps $${report%.txt}.lamps; \
	done

$(BUILD)/test_core: test_core.c $(CORE)/lamparray.c $(CORE)/spectrum.c $(CORE)/lamparray.h $(CORE)/spectrum.h
	mkdir -p $(BUILD)
	$(CC) $(CFLAGS) -I$(CORE) -o $@ test_core.c $(CORE)/lamparray.c $(CORE)/spectrum.c

clean:
	rm -rf $(BUILD)
