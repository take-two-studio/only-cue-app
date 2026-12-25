.PHONY: setup generate open xcode verify verify-ui verify-windows ui-baseline clean-tests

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

# What tests leave on this Mac, including the build. `verify` and `verify-ui`
# do this themselves; this is for runs started from Xcode.
clean-tests:
	rm -f logs/keep-ui-build
	scripts/dev/clean-test-artifacts.sh --build

# On Windows (Git Bash): the WinUI app, its headless and UI tests. Takes over the
# screen for about three minutes. Required before pushing windows/ changes.
verify-windows:
	bash scripts/dev/verify-windows.sh
