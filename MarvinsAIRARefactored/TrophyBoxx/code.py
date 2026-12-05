import os
import time
import board
import busio
import usb_cdc
import supervisor
import microcontroller

from adafruit_neotrellis.neotrellis import NeoTrellis
from adafruit_neotrellis.multitrellis import MultiTrellis

# TrophyBoxx firmware
#
# The TrophyBoxx is the same hardware as the AdminBoxx (an 8 x 4 NeoTrellis LED
# grid on the same USB board) but with LEDs only - no buttons. It only shows
# flag colors sent by the AdminBoxx app.
#
# It speaks the same serial protocol as the AdminBoxx firmware with one
# deliberate difference: the version request (command 130) is answered with
# "T<version>" instead of "V<version>". That is how the app tells the two
# devices apart - the AdminBoxx connection only accepts "V..." and the
# TrophyBoxx connection only accepts "T...", so neither one ever claims (or
# pushes its firmware onto) the other device.

# Version
VERSION = "1.0.0"

# Configuration
num_rows = 4
num_columns = 8
heartbeat_timeout = 2

# boot.py self-update: the firmware update protocol can only rewrite code.py,
# so code.py carries the desired boot.py contents and rewrites the file on the
# device whenever it differs, then hard-resets so the new USB configuration
# takes effect. In recovery mode the filesystem belongs to the host PC, the
# write raises OSError, and the update is skipped (recovery mode intentionally
# keeps the console and USB drive enabled).
#
# IMPORTANT: Keep BOOT_PY identical to the boot.py file in the repo.
BOOT_PY = """\
import usb_cdc
import storage
import os
import time

# TrophyBoxx boot.py - version 1
#
# SimHub protection: SimHub's Arduino feature opens every free COM port and
# writes its protocol handshake, which begins with byte 0x03. On the
# CircuitPython console (REPL) port, 0x03 is Ctrl-C, which raises
# KeyboardInterrupt, stops code.py, and leaves the board dead at the REPL
# until it is power cycled. To protect against this, the console port is only
# enabled in recovery mode - in normal operation only the data port exists,
# and the data port treats 0x03 as ordinary data.
#
# The TrophyBoxx has no buttons, so there is no recovery button. To reach the
# files, start the board in CircuitPython safe mode (boot.py and code.py do
# not run in safe mode, so the USB drive and console come up as usual). Putting
# an enable_usb_drive.txt file on the drive then keeps the USB drive and the
# console enabled on normal boots until that file is removed again.
#
# IMPORTANT: Keep this file identical to the BOOT_PY constant in code.py -
# code.py rewrites boot.py on the device whenever the two differ.

# Wait briefly to ensure file system is ready
time.sleep(0.5)

if "enable_usb_drive.txt" in os.listdir("/"):
    print("Recovery mode - enabling USB drive and serial console.")
    usb_cdc.enable(console=True, data=True)
    storage.enable_usb_drive()

else:
    print("Normal mode - disabling USB drive and serial console.")
    usb_cdc.enable(console=False, data=True)
    storage.disable_usb_drive()
"""

try:
    try:
        with open("/boot.py") as f:
            current_boot_py = f.read()

    except OSError:
        current_boot_py = ""

    if current_boot_py != BOOT_PY:
        print("Updating boot.py.")

        with open("/boot.py", "w") as f:
            f.write(BOOT_PY)

        with open("/boot.py") as f:
            update_verified = f.read() == BOOT_PY

        if update_verified:
            print("boot.py updated - hard resetting to apply the new USB configuration.")
            time.sleep(0.5)
            microcontroller.reset()

        else:
            print("boot.py update verification failed - continuing without resetting.")

except Exception as e:
    print(f"Skipped boot.py update: {e}")

# Color constants
disabled = (0, 0, 0)

white = (32, 32, 32)
yellow = (32, 32, 0)

dark_white = (4, 4, 4)
dark_yellow = (4, 4, 0)

# Hardware watchdog: if the main loop or any I2C call ever stalls (for example a
# power glitch on PC restart leaves the NeoTrellis bus wedged mid-startup), the
# board hard-resets and re-runs startup instead of freezing with LEDs half-lit
# until it is physically unplugged. Wrapped in try/except so the firmware still
# runs on any board that lacks watchdog support.
try:
    from watchdog import WatchDogMode

    watchdog = microcontroller.watchdog
    watchdog.timeout = 5
    watchdog.mode = WatchDogMode.RESET
    watchdog.feed()
    print("Watchdog enabled.")

except Exception as e:
    watchdog = None
    print(f"Watchdog not available: {e}")

def feed_watchdog():
    if watchdog is not None:
        watchdog.feed()

# Give the NeoTrellis boards a moment to settle after a (possibly glitchy) power-up
time.sleep(1)

# Initialize I2C and trellis, retrying so a transient power/I2C glitch self-recovers
# instead of hanging. If the bus was already claimed on a failed attempt, deinit it
# first so the pins are free for the next try.
i2c_bus = None
trellis = None

while True:
    try:
        if i2c_bus is None:
            i2c_bus = busio.I2C(board.SCL, board.SDA)

        trellis = MultiTrellis([[NeoTrellis(i2c_bus, addr=0x2E), NeoTrellis(i2c_bus, addr=0x2F)]])
        break

    except Exception as e:
        print(f"I2C/trellis init failed, retrying: {e}")

        if i2c_bus is not None:
            try:
                i2c_bus.deinit()

            except Exception:
                pass

            i2c_bus = None

        feed_watchdog()
        time.sleep(1)

# Set all LEDs to one color
def set_all_leds(color):
    for y in range(num_rows):
        for x in range(num_columns):
            trellis.color(x, y, color)

# Indicate startup
print("Starting up.")

feed_watchdog()

set_all_leds(white)
time.sleep(0.4)
set_all_leds(disabled)
time.sleep(0.4)
set_all_leds(white)
time.sleep(0.4)
set_all_leds(disabled)
time.sleep(0.4)
set_all_leds(white)
time.sleep(0.4)

# Buffer for storing incoming data
buffer = bytearray()
usb_was_connected = True
app_was_connected = True
force_update_leds = True
last_command_time = 0

# Send a message to the PC app
def send_to_pc(message):
    usb_cdc.data.write((message + "\n").encode())
    print(f"[send_to_pc] {message}")

def non_blocking_sleep(duration):
    start = time.monotonic()

    while time.monotonic() - start < duration:
        if usb_cdc.data.in_waiting:
            return

        feed_watchdog()
        time.sleep(0.01)

# Function to flash an LED 3 times
def flash_led(x, y, color):
    trellis.color(x, y, color)
    non_blocking_sleep(0.5)
    trellis.color(x, y, disabled)
    non_blocking_sleep(0.5)
    trellis.color(x, y, color)
    non_blocking_sleep(0.5)
    trellis.color(x, y, disabled)
    non_blocking_sleep(0.5)
    trellis.color(x, y, color)
    non_blocking_sleep(0.5)

# Successful startup
print("Started up OK.")
set_all_leds(disabled)

# Main loop
while True:
    current_time = time.monotonic()
    feed_watchdog()

    while usb_cdc.data.in_waiting:
        feed_watchdog()
        current_time = time.monotonic()
        byte = usb_cdc.data.read(1)

        if byte:
            buffer.append(byte[0])

            if byte[0] == 255:  # End of message

                # keep-alive (command 128)
                if len(buffer) == 2 and buffer[0] == 128:
                    last_command_time = current_time

                # set LED color (command 129)
                elif len(buffer) == 6 and buffer[0] == 129:
                    led = buffer[1]
                    r = buffer[2]
                    g = buffer[3]
                    b = buffer[4]

                    if 0 <= led < 32 and all(v <= 127 for v in (r, g, b)):
                        x = led % num_columns
                        y = led // num_columns
                        trellis.color(x, y, (r, g, b))
                        last_command_time = current_time

                    else:
                        print("Invalid values for LED color command.")

                # send version (command 130) - "T" marks this as a TrophyBoxx (the AdminBoxx answers "V")
                elif len(buffer) == 2 and buffer[0] == 130:
                    send_to_pc(f"T{VERSION}")

                # start update (command 131)
                elif len(buffer) == 2 and buffer[0] == 131:
                    print("Starting new update.")

                    try:
                        os.stat("/update.py")
                        os.remove("/update.py")
                        print("Removed previous update.py file.")

                    except OSError:
                        print("No existing update.py file to remove.")

                    send_to_pc("N")

                # next update line (command 132)
                elif len(buffer) >= 2 and buffer[0] == 132:
                    try:
                        line = buffer[1:-1].decode("ascii", "ignore")

                        with open("/update.py", "a") as f:
                            f.write(line + "\n")

                        print("Appended line to update.py file.")
                        send_to_pc("N")

                    except Exception as e:
                        print(f"Error writing line to update.py file: {e}")

                # complete update and reboot (command 133)
                elif len(buffer) == 2 and buffer[0] == 133:
                    try:
                        os.stat("/update.py")

                        with open("/update.py", "r") as src:
                            contents = src.read()

                        with open("/code.py", "w") as dst:
                            dst.write(contents)

                        print("Overwrote the code.py with update.py contents.")
                        time.sleep(1)
                        supervisor.reload()

                    except OSError:
                        print("update.py not found, skipping rename")

                # invalid command
                else:
                    print("Malformed command received.")

                # clear buffer
                buffer = bytearray()

    usb_connected = supervisor.runtime.usb_connected
    app_connected = current_time - last_command_time < heartbeat_timeout

    usb_changed = usb_connected != usb_was_connected
    app_changed = app_connected != app_was_connected

    # Not talking to the app: blank the grid and show a status LED (white = no USB, yellow = waiting for the app)
    if usb_changed or (app_changed and not app_connected) or force_update_leds:
        set_all_leds(disabled)

        if not usb_connected:
            flash_led(3, 3, white)

        else:
            flash_led(3, 3, yellow)

        non_blocking_sleep(300)

        if not usb_connected:
            trellis.color(3, 3, dark_white)

        else:
            trellis.color(3, 3, dark_yellow)

        force_update_leds = False

    usb_was_connected = usb_connected
    app_was_connected = app_connected

    time.sleep(0.01)
