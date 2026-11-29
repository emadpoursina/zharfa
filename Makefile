# Zharfa — Docker Compose shortcuts.
# Thin wrappers over deploy/zharfa.sh so the stack can be driven with make.
# The helper keeps its own env checks; in demo mode it also starts the Mabna
# simulator and includes docker-compose.purchasing-dev.yml (plus 9router when present).

.PHONY: up down

# Build (if needed) and start the stack in the background.
up:
	./deploy/zharfa.sh up

# Stop the stack; the database volume is kept.
down:
	./deploy/zharfa.sh down
