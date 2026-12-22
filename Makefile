.PHONY: setup generate open xcode verify verify-ui ui-baseline

# Once per clone: enables the pre-push hook.
setup:
	git config core.hooksPath .githooks

generate:
	xcodegen generate

open:
	open OnlyCue.xcodeproj

xcode: generate open

# Everything that does not need the screen. Required before pushing source.
verify:
	scripts/dev/verify.sh

# Behavioral UI tests. Takes over the screen. Required before pushing app changes.
verify-ui:
	scripts/dev/verify-ui.sh

# Screenshot / Figma-baseline generators, run when refreshing baselines.
ui-baseline:
	scripts/dev/verify-ui.sh --baseline
