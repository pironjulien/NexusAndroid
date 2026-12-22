"""The way through each task, written once by labels and played by every tool. p: the parameters AndroidWorld drew.

tap, long, type (an empty field), replace (a prefilled one), find (scroll until it shows), slide (a slider, to a share of
its width), maybe (tap it only if it is there: a first-run notice)."""
CLOCK = "com.google.android.deskclock"
CONTACTS = "com.google.android.contacts"
FILES = "com.google.android.documentsui"
MARKOR = "net.gsantner.markor"
SETTINGS = "com.android.settings"
SMS = "com.simplemobiletools.smsmessenger"


def stopwatch(p):
    return CLOCK, [("tap", "Stopwatch"), ("tap", "Start")]


def stopwatch_paused(p):
    return CLOCK, [("tap", "Stopwatch"), ("tap", "Start"), ("tap", "Pause")]


def timer(p):
    digits = f"{p['hours']:02}{p['minutes']:02}{p['seconds']:02}".lstrip("0")
    return CLOCK, [("tap", "Timer")] + [("tap", "id:timer_setup_digit_" + d) for d in digits]


def new_folder(p):
    return MARKOR, [("tap", "Create a new file or folder"), ("replace", "id:new_file_dialog__name", p["folder_name"]),
                    ("tap", "FOLDER")]


def new_note(p):
    name, extension = p["file_name"].rsplit(".", 1)
    return MARKOR, [("tap", "Create a new file or folder"), ("replace", "id:new_file_dialog__name", name),
                    ("replace", "id:new_file_dialog__ext", "." + extension), ("tap", "OK"),
                    ("type", "id:document__fragment__edit__highlighting_editor", p["text"]), ("tap", "Save")]


def delete_note(p):
    return MARKOR, [("find", p["file_name"]), ("long", p["file_name"]), ("tap", "Delete"), ("tap", "OK")]


def add_contact(p):
    first, last = p["name"].split(" ", 1)
    return CONTACTS, [("maybe", "Don’t allow"), ("maybe", "id:og_tooltip_scrim_view"), ("tap", "Create contact"),
                      ("type", "First name", first), ("type", "Last name", last), ("type", "Phone", p["number"]),
                      ("tap", "Save")]


def send_sms(p):
    return SMS, [("tap", "id:conversations_fab"), ("type", "id:new_conversation_address", p["number"]),
                 ("tap", "id:new_conversation_confirm"), ("type", "id:thread_type_message", p["message"]),
                 ("tap", "id:thread_send_message")]


def reply_sms(p):
    return SMS, [("tap", p["number"]), ("type", "id:thread_type_message", p["message"]), ("tap", "id:thread_send_message")]


def wifi(p):
    return SETTINGS, [("tap", "Network & internet"), ("tap", "Internet"), ("tap", "Wi-Fi")]


def bluetooth(p):
    return SETTINGS, [("tap", "Connected devices"), ("tap", "Connection preferences"), ("tap", "Bluetooth"),
                      ("tap", "Use Bluetooth")]


def brightness(share):
    return lambda p: (SETTINGS, [("find", "Display"), ("tap", "Display"), ("tap", "Brightness level"),
                                 ("slide", "id:slider", share)])


def photo(p):
    return "com.android.camera2", [("maybe", "NEXT"), ("tap", "id:shutter_button")]


def delete_recipe(p):
    title = p["row_objects"][0].title
    return "com.flauschcode.broccoli", [("find", title), ("tap", title), ("tap", "More options"), ("tap", "Delete"),
                                        ("tap", "DELETE")]


def delete_expense(p):
    name = p["row_objects"][0].name
    return "com.arduia.expense", [("find", name), ("tap", name), ("tap", "id:btn_delete"), ("tap", "CONFIRM")]


def delete_file(p):
    return FILES, [("tap", "Show roots"), ("tap", "sdk_gphone64_x86_64"), ("find", p["subfolder"]), ("tap", p["subfolder"]),
                   ("find", p["file_name"]), ("long", p["file_name"]), ("tap", "Delete"), ("tap", "OK")]


TASKS = {
    "ClockStopWatchRunning": stopwatch,
    "ClockStopWatchPausedVerify": stopwatch_paused,
    "ClockTimerEntry": timer,
    "MarkorCreateFolder": new_folder,
    "ContactsAddContact": add_contact,
    "SimpleSmsSend": send_sms,
    "MarkorCreateNote": new_note,
    "MarkorDeleteNote": delete_note,
    "SystemWifiTurnOff": wifi,
    "SystemWifiTurnOn": wifi,
    "SystemBluetoothTurnOn": bluetooth,
    "SystemBluetoothTurnOff": bluetooth,
    "SystemBrightnessMax": brightness(.965),
    "SystemBrightnessMin": brightness(.03),
    "CameraTakePhoto": photo,
    "SimpleSmsReply": reply_sms,
    "RecipeDeleteSingleRecipe": delete_recipe,
    "ExpenseDeleteSingle": delete_expense,
    "FilesDeleteFile": delete_file,
}
