# Zharfa — Docker Compose shortcuts.
# Thin wrappers over deploy/zharfa.sh so the stack can be driven with make.
# The helper keeps its own env checks; in demo mode it also starts the Mabna
# simulator and includes docker-compose.purchasing-dev.yml (plus 9router when present).

.PHONY: up down load-real

# Folder with the real-install dumps (the newest zharfa-*.dump is loaded by load-real).
REAL_DUMP_DIR ?= $(HOME)/zharfa-real-backups

# Build (if needed) and start the stack in the background.
up:
	./deploy/zharfa.sh up

# Stop the stack; the database volume is kept.
down:
	./deploy/zharfa.sh down

# Development only: start the stack, then replace its database with the newest
# real dump. The dump is copied into deploy/backups (gitignored) first.
load-real: up
	@f=$$(ls -t "$(REAL_DUMP_DIR)"/zharfa-*.dump 2>/dev/null | head -n 1); \
	if [ -z "$$f" ]; then echo "No zharfa-*.dump in $(REAL_DUMP_DIR)" >&2; exit 1; fi; \
	mkdir -p deploy/backups && cp "$$f" deploy/backups/ && ./deploy/zharfa.sh restore "$$(basename "$$f")"
