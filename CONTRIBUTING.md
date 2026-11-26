# Contributing

Community contributions are welcome!

The goal is to expand native Linux compatibility for HyperX
peripherals while preserving the original NGENUITY interface.

## Hardware testing

You do not need programming experience to contribute.

If you own a HyperX peripheral, open a hardware compatibility
issue and report:

- Exact device model.
- USB vendor and product IDs.
- Wired or wireless connection.
- Linux distribution and desktop environment.
- Backend version and project commit.
- Features tested successfully.
- Features that fail or remain untested.

Use `lsusb` to identify USB vendor and product IDs.

Do not publish device serial numbers, credentials or personal data.

## Pull requests

Anyone can propose changes:

1. Fork this repository.
2. Create a feature branch.
3. Implement and test your changes.
4. Document the results.
5. Open a pull request against the main branch.

Maintainers will review all proposed changes before merging.

## Development principles

- Preserve the original NGENUITY graphical interface.
- Prefer native Linux platform integration.
- Keep the upstream backend independent.
- Separate backend support from verified GUI compatibility.
- Verify hardware changes on physical devices.
- Preserve existing device functionality.
- Do not enable firmware updates or factory resets without
  a separately reviewed implementation.
- Avoid unverified persistent hardware writes.

## Copyright and licensing

Only submit code that you have the right to contribute.

Do not upload proprietary HyperX binaries, firmware,
decompiled proprietary source code or extracted graphical assets.

The original NGENUITY application must be obtained separately
and imported locally by each user.

Contributions to the compatibility code are made under
the repository's MIT License.

See LICENSE and NOTICE.md.
