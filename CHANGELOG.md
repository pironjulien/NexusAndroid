# Changelog

All notable changes to this project are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.7.0] - 2027-01-01

### Changed
- `launch` in the background: with the Codex and Antigravity plugins too, the app a conversation opened there goes at once to another one that
  asks for it, as soon as its turn has ended, and that of the Codex sub-agents that used it. Codex calls the local service itself;
  Antigravity starts one short program at the end of a turn, which gives the service the id of the conversation and nothing else.
  In Codex, the plugin's hooks have to be trusted once, as any plugin's.
- `launch`, `look`, `act`, `draft`, `web`, `map`: each conversation of Codex, Claude Code and Antigravity has its own background screens. Those of
  Antigravity shared one, and took each other's place. `launch` now names the screen there too; the other calls give that name as `screen`. A
  conversation is no longer offered the screen of another, and is refused if it names it while the other one is in its turn. An app that
  Antigravity opened there just before this update has to be launched again: its next call says so, and never goes to your screen instead.

### Fixed
- `launch` in the background, with the Claude Code plugin: an interrupted turn, or one that ends on an error, now leaves its app to the others at
  once, or as soon as its last sub-agent has ended. It kept the 30 s. A call of another MCP server still waiting in the background no longer
  keeps the app either.
- `files`: with Antigravity and Codex, a copy of up to ten minutes is no longer given up by the AI app after 3 minutes (Antigravity) or 5 (Codex).
  Setup adds the longer time to an entry that has none; one you chose is kept.

## [1.6.13] - 2027-01-01

### Changed
- `launch` in the background, with the Claude Code plugin: once a conversation has ended its turn, the app it opened there goes at once to
  another conversation that asks for it, without the 30 s. The screen stays open, and the conversation takes it up again by using it. It is
  closed when the conversation ends, not 20 minutes later. A text not sent yet (a search does not count), or an action that waits for your
  yes, keeps the former rule, and so does a turn whose end does not say whether a sub-agent is still at work.
  The plugin's hooks call the local service directly: they start no program.
- `act`, `launch`, `draft`, `capture`: while a call waits for you to put the phone down (20 s at most), the other AI apps go on working
  on it out of your sight; they were kept waiting, then refused. A call that has already sent something is never started again.
- `files`: the phone stays free for the other calls while a file is copied. If it cannot be reached again at the end of a `push`, the whole copy
  stays on it and the error gives its name.
- `capture`: a finished video that its AI never came for no longer blocks other videos and other phones. It is copied to the folder chosen at
  its start when another call needs the phone; a later `stop` gives its path, a later `discard` sends it to the Recycle Bin, unless its path
  was already given by a newer `start`. A copy that would hold the phone for more than 20 s is left to its AI, as before.

## [1.6.12] - 2027-01-01

### Fixed
- `look`, `act` and `launch` in the background: the system's brightness slider there is that of the background screen, since Android gives
  each screen its own. It showed 0 %, and a drag was told done while the phone stayed as it was. The answer now says so, and a gesture on
  it is refused with what to use instead: `settings` (brightness), or the app on the user's own screen.
- `act` in the background on Android 14: the items of a menu, or the page under a tip, could not be pressed (« Foreground app unknown »).
  Android names no app for that screen while a menu has its focus; it is now read from the activity at work there.
- `scroll` with `until`, in the background: when Android drops the finger because the page is drawn anew (just after the size of the texts
  changed), the screen is read again and the search goes on, instead of stopping on « effect unknown ». A plain `scroll` says what happened.
- `look`, `act`, `launch`: a list cut at 300 elements first leaves out those without a size, which nobody can see or press. In an app
  made of web pages, they could fill the list and hide the page in front.

## [1.6.11] - 2027-01-01

### Fixed
- Long calls (`files` with a large photo or video over Wi-Fi, installing an app: up to 10 minutes) are no longer silent, which made AI apps
  such as Claude give up on them: an app that reads event streams gets the start of the answer at once, then a sign of life every 30 s (a
  progress notification if it asked for progress). The others still get plain JSON.
- `files`: a copy that is cut or cancelled no longer leaves a truncated file under the real name, on the PC or on the phone. The file is
  copied under a temporary name, takes its own once whole, and never replaces one that is already there.
- `files`: a folder whose copy to the PC is cut keeps the files already copied, in a folder named `nexus-….partial`; the error gives its path
  and says that it is incomplete.

## [1.6.10] - 2026-12-31

### Fixed
- `act`: the empty part of a scrolling container no longer passes for a cover. In Google Maps, the search field could not be pressed: the
  container of the sheet at the bottom is as large as the screen. A point given there is judged on what stands under it.
- `act`: a button drawn twice in one place (the modes of Samsung's camera) is pressed instead of being told ambiguous or covered.
- `scroll` with `until`, in the background, phone asleep: lists then move by whole pages, and a row hidden by a bar that floats over the
  list (the search of Samsung's Settings) could be jumped over and told missing. That notch is now the finger's own.

## [1.6.9] - 2026-12-31

### Added
- `messages`: an RCS group is listed under its name, read in the identifier of its messages, and opened by it
  (`contact="Family"`); a contact of that very name comes first.

### Changed
- `act`: a text of several lines typed in a text field of an app asks for no agreement any more: its line breaks are pasted, never
  pressed as Enter, and sending stays a press that asks. A terminal, a remote desktop and a web page still ask.

## [1.6.8] - 2026-12-31

### Fixed
- `draft`: the step given to send the draft always names the Send button. A message of the conversation that said "send" could be
  named in its place: pressing it sent nothing.

## [1.6.7] - 2026-12-31

### Fixed
- `act`, `launch` on the user's own screen (`screen="phone"`): a page that opens or closes is waited for until it has slid in, before its
  list is told and before the next step. On a Fold with Android 17, 3 lists out of 9 gave places at `0,0` or some 200 to 260 px beside
  their own, for up to half a second; 13 out of 13 are right now, and a change of page takes about 1.1 s. The background
  screen, used by default, was not concerned.

## [1.6.6] - 2026-12-31

### Fixed
- `act`: a button whose name goes a little past its edges (the attachments of Google Messages) no longer passes for a button without a name,
  which asked for an agreement to open the gallery.
- `act`: a sheet, a dialog or a page that slides in is waited for before the next step. Android may give one same place to its elements for as
  long as they slide: the next step pressed there, beside its target, and the end of the slide passed for its effect.
- `act`: a press after which the page has only finished sliding is told unverified (`~`), no longer done.
- `look`, `act`: places are read again at each look on the user's screen too. Those read while a page slid in could be kept.
- Guide: how to attach a photo while the phone is locked, where Android keeps the photo picker empty.

## [1.6.5] - 2026-12-31

### Changed
- Background screen: an app another conversation is at work in is waited for (40 s at most) instead of refused at once. It comes as soon as
  that conversation closes it, or leaves it alone for 30 s. One that was over, or a script that had failed, kept it for 20 minutes.

### Fixed
- `act`, `scroll` with `until`: a list that loads its older rows as it goes (a long conversation) no longer passes for ended while they
  come. The element looked for was told missing.
- Background screen: an app already open on a screen of the same client is named with that screen, to go on
  there at once. The answer blamed another conversation and said to try again.
- Background screen: a client with sessions that gives the name of a screen gets an error. The name was ignored, and the call could go to
  the user's screen.
- `logs` (`anr`) answers that there is none when no app froze, instead of failing.

## [1.6.4] - 2026-12-31

### Fixed
- Background screen: its image is no longer black once the phone's own screen has been wholly off. The list was right, `look(show="both")`
  showed nothing.
- `draft`, clients without sessions: the name of the screen is no longer masked as a code in the step that sends the message.

## [1.6.3] - 2026-12-31

### Fixed
- Background screen: it keeps working once the phone's own screen is wholly off. A few minutes after the phone fell asleep, on a Samsung, it
  went off with it, its apps stopped and it read as empty. It is now kept on alone, without waking the phone.

## [1.6.2] - 2026-12-31

### Fixed
- `web`: a code is masked when it stands a few lines away from the words that name it, in a list (backup codes) or made of letters and digits.
  It was given in clear.
- A look no longer passes for the agent's own touch: a gesture on the user's screen could leave while they had the phone in hand.
- `[N]`: a number never passes to another row that the answer does not show (`query`, image alone). It could press that row.
- `act`: a routine names a row by its text when several share its id, instead of an id that cannot be replayed or names another row.
- `act`: the name of who wrote (`sender`) no longer passes for a Send button, which asked for an agreement to open a mail.
- `act`: a gesture sent just before the emergency stop is told as sent, effect unknown, instead of failed.
- Background screen: a link that drops no longer closes it with its apps; a service that restarts gives back what its sessions had open;
  another version of the phone helper asks for the apps back before it takes over.
- `web` and `map` (`note`) follow the background screen, and take its name (`screen`). `web` failed after a `launch` in Claude Code, and
  `note` kept the page the user had in front.
- `capture`: a banking app open on a background screen no longer ends the video of the user's screen nor blocks a screenshot.
- `capture` and `look` say when an image is black because the app forbids captures, and `capture` when codes could not all be masked.
- `notifications`: an indented line in the text of one no longer hides those after it.
- `messages`, `notifications`, `info`: a date of another year says its year. `messages` finds a number that is in no address book.
- `settings`: Wi-Fi turned off by the airplane mode reads off.
- After a lost link, the rest of the call never goes to another device plugged into the PC.
- Setup and updates keep what the user added to the entry of an AI app (`env`, `disabled`). Setup started from the stable launcher works for
  the installed version, which the clean-up no longer removes.

## [1.6.1] - 2026-12-31

### Fixed
- Background screen, clients without sessions (Claude Code): `launch` and `draft` name the screen in every answer, `then="none"` included, and
  in the exact step that sends a draft. The next step had to fail once to learn it.
- Background screen: a page is read once it stands still. While it slid in, its elements were listed beside their place, codes could be
  blacked out beside theirs on the image, and `draft` did not give the step that sends the message.

## [1.6.0] - 2026-12-31

### Added
- Background screen: `launch` and `draft` open the app on a display of the phone that the user does not see, and `look` and `act`
  work there. The user keeps their screen, keyboard and clipboard; it works with the phone asleep and locked, without waking it.
  One per conversation, closed by the key `home` or after 20 minutes without use: the app stays open behind the user's screen, with its
  tabs and its place. An app the user has in front is never taken. Same safeguards, masks and agreements as on
  the user's screen. Android 14 or later; older phones keep working on their screen, and the answer says so.
- `screen` on `launch`, `draft`, `map`, `look` and `act`: `phone` for the user's own screen.
- `act`: `targets` checks several photos, mails or boxes in one step, each read back. Eight photos took 0.9 s on a Fold over
  Wi-Fi, instead of 0.3 to 1.5 s each.

### Changed
- `launch`, `draft` and `map` (`open`) no longer open on the user's screen by default: `screen="phone"` does.
- `act` in a session that has seen no screen yet asks for a `launch` or a `look` first, instead of acting on the user's screen.
- Guide: which route to take, no pause nor image that the element list makes useless.

## [1.5.5] - 2026-12-29

### Fixed
- Several phones: after a failed start of the phone helper on one phone, or with serial numbers that end alike, a read could show the
  other phone's screen or messages.
- `device`: naming the registered phone reaches it even when `NEXUS_ANDROID_SERIAL` is set to another one.
- `capture`: a `stop` sent just as the video ends by itself saves the video. It could erase it.
- `capture`: an update of the shared server waits for a video in progress, and for the time its client has to collect it. The video
  was lost.
- `web`: a page that does not answer within 20 s says so, with what to do, instead of "The operation was canceled".
- `map`: `diff` gives the date of the snapshot it compares with, and says when none is as old as `since`.
- `map`: paths start with the name of the Settings app in the phone's language, instead of always "Paramètres".
- Installer: an update of the shared server waits for the former one to leave its port before starting the new one, and says so when it
  is still busy after 30 s.
- The adb port forwards of phone helpers that have ended are removed instead of adding up.
- `act`: an icon drawn over a button is judged by the name of that button in every app. Outside messaging and mail apps, a tap aimed at the
  icon of a "Pay" button left without asking for the agreement.
- `act`: a routine is not saved when a point aimed inside a slider or a large area, or two points of one element, cannot be found again. It was
  replayed at the centre: another gesture, said done.
- `act`: a routine finds a word read on the image by its text. It kept the rank of the line, and could press another one.
- `act`: a routine is not saved when its target is only known by a masked text, which went in clear to its file, or by a text such as `[2]`
  or `id:...`, replayed as another kind of target, or made of spaces only.
- Screen timeout: with several AI apps set to a different `NEXUS_ANDROID_AWAKE_IDLE`, the original value comes back, and 30 minutes
  chosen by the user meanwhile is kept, even when the link drops while the value is changed. In that case too, the server
  tries to put the original value back after the idle delay, without waiting for another call.
- `phone`: with several phones, `kept_awake_until` is given only for the one kept awake.
- `files`: a phone file whose name holds a character Windows refuses, such as `:`, is copied with `_` in its place. It was refused as a
  sensitive path.
- `messages` and `draft`: a contact whose name begins another one ("Paul" beside "Paul Martin") is found by its exact name.
- `messages`: the date to give for the next page carries its time offset; in the hour repeated when summer time ends, the same page could
  come back.
- `info`: an all-day event has its own date at midnight. West of Greenwich it was given for the day before.
- `info`: a list of events or contacts cut short says how many are left out, and from which day for events.
- `messages`: a text of the user that failed or is still waiting to leave is given as `me (NOT SENT)` or `me (sending)`, a draft as
  `me (draft)`. It was given as written by the contact.
- `messages`: messages of the same second, and conversations of the same date, are no longer lost between two pages: the `before` to give
  for the next page also names the last one shown.
- `logs`: an app that freezes twice within a minute has both freezes listed, and `query` finds words at the
  end of a long reason. A freeze is left out as a duplicate only when Android's drop box holds a later entry with the same reason; in
  doubt both are listed.
- `look` and `act`: a text holding a character XML refuses (such as U+FFFF) no longer makes the whole screen unreadable.
- Android 11 and earlier: the phone's state is read directly, without falling back to the slower command each time.
- `act`: a `zoom` that cannot start no longer leaves an adb port forward behind.
- `setup`: a download of adb that fails or stops half-way says what to do instead of crashing or waiting forever, and an adb slow to
  answer the first time is asked again.
- `setup`: Codex settings written after our entry as `[[...]]`, or under a name holding brackets, are kept. They were removed with an old
  entry of ours.
- Antigravity Marketplace plugin: when the service stops during a call, the answer says that its effect is unknown and to look first. It
  said to start the service, and the gestures could be done twice.
- Screens whose words are read on the image: each image is read once, so `look` and `act` answer sooner.

### Changed
- Pinch zoom uses the scrcpy server 5.1 instead of 5.0.1, downloaded once by `setup` or when the server starts.

## [1.5.4] - 2026-12-28

### Fixed
- `act`: `scroll` with an `amount` stops as soon as the user touches the phone or another app comes to the front, like `scroll until`: the
  notches left went on in the app the user had just opened. It says how many were done.
- `act`: a `remember` name that is not valid (a space in it) is refused before the first gesture. It was refused after the last one, and the
  answer, an error, said nothing of the gestures done. A routine file that cannot be written is said in the report, which stays.
- `act`: ctrl+a in a field is `✓` only when all its text is selected. Anything that changed on the screen meanwhile, such as a suggestion,
  was enough, and the text typed next was added instead of replacing.
- `logs` (`kind=tool`) says how many lines it really gives, as `kind=recent` does since 1.5.3.

## [1.5.3] - 2026-12-28

### Fixed
- `logs` (`kind=recent`): `query` finds words at the end of a line longer than 1,000 characters. They were searched after the cut, so an
  error could be answered as absent from the log. The line given shows its start, then the words found.
- `logs` says how many lines it really gives, and how many older ones its 30,000 characters leave out: it announced 40 lines and gave 29.

## [1.5.2] - 2026-12-27

### Fixed
- `act`: on a Samsung home screen (One UI), `drag` onto a neighbouring icon makes a folder instead of swapping the two. The icon waits
  over its own place while the screen is read, then goes straight onto the target. Tried on a Galaxy Fold: 3 folders out of 3; on the
  Pixel launcher, still 9 out of 9.

## [1.5.1] - 2026-12-27

### Fixed
- `act`: on the home screen, `drag` drops where the target went. Lifting an icon shrinks the page to make room, and a drop aimed at the
  old place pushed the target aside instead of making a folder, near the edges above all. The target is now found again once the icon is
  lifted, by the words of the screen before and after. Nine icons dropped on another one, on the emulator (Pixel launcher): 9 folders,
  against 4 before; such a drag takes 2.5 s instead of 1.8. The icon goes back to its place if the link drops, the call is
  cancelled or the emergency stop is pressed. In the other apps, `drag` is unchanged.

## [1.5.0] - 2026-12-26

### Added
- A button without an id that only an icon font draws, as in many React Native apps, is listed with the name that the app's own
  font gives its icon: `(icon: attachment)`. The fonts are read on the phone once per version of the app and the names
  kept on the PC. The first list waits half a second for them at most (0.2 to 0.35 s on the emulator), then goes without: they come
  with a later one. A font that is damaged or slow to arrive changes neither the answer nor the link with the phone; on a very slow link, the calls
  made while it is read (4 s at most) take longer.
  An icon that two or three fonts of the app name differently keeps their names (`display or
  send`). No safeguard relies on that name: such a button asks for the same agreement as before, whose summary now tells the
  icon too.
- `act`: `wait` that names nothing is a pause of `timeout` seconds (2 by default). It was refused, and agents waited for a text that
  could not come: a failure, an image, and the rest of the batch dropped. A `wait` whose text is empty, or given in `target` or
  `until`, is still refused, and the refusal says where to put it.

### Changed
- Shorter lists, by 15 to 55 % on the first screen of ten apps (`look` on the emulator, against 1.4.1): the labels that make up the name of
  the button holding them are no longer listed again (they stay targets), the class of an element without words is told once,
  and an id of the app is shown without its package (`#send`; `id:` still takes both forms).
- `act` and `launch` no longer send again a list identical to the last one the session received, for example when an
  agreement is asked: the answer says so. `look` always gives it, and stateless HTTP clients always get it.
- `launch` tells the app opened, without the output of Android's `am start`, and no longer stops at the logo that an app shows
  first: it waits up to 2.5 s for something to press, to scroll or to write in.
- A gesture followed by a `wait` is given the time of that wait, 5 s at most, to show its effect. A page that took more than 0.6 s
  to open was reported `~`, and the wait itself was dropped.

### Fixed
- A `/pattern/`, a `desc:` or a `query` written with a plain space did not find a text drawn with a non-breaking one ("Town Square",
  "4:46 PM"), which looks the same in the list: the wait ran out with the text on the screen.
- Several fields typed by their `[N]` in one `act`: "Target changed since look" on the field that the keyboard had made shorter
  (the body of a mail). It is followed only right after typing in the same page, with the keyboard shown and everything above the
  field as it was: an empty field at the same place may belong to another conversation.
- The report of gestures already sent is no longer lost when the screen that follows them cannot be read, whatever the failure.

## [1.4.1] - 2026-12-26

### Changed
- Enter in the address bar of a known browser, Firefox apart, opens the page with no agreement, like the suggestion below it. It
  still asks in a field of the page, from a protected site or towards one (bank...), for a payment link (`lydia.me`, `sumup.link`:
  the same ones as `open_url`), for a web address whose site cannot be read, and for one that runs a script or opens another app
  (`javascript:`, `tel:`).
- The summary of an agreement shows the words of a row that has no name of its own ("Send to (380) 013-8888") instead of
  "unnamed ViewGroup". Choosing a recipient still asks: the screen does not prove that the row sends nothing.
- Codes: the date or the year in the name of a file (`archive_20250821.zip`) is no longer hidden. Where "source code" is the only
  code the screen speaks of, dates and years introduced as such are readable too ("in 2025", "on 20250821"); every other number
  there stays hidden ("GitHub: 2026").

### Fixed
- The back, home and recent keys asked for an agreement when the page that had the focus spoke of paying or sending (a contract).
- Since 1.4.0, the menu of a file asked for an agreement in a chat app: the field that searches the files of a channel passed for
  one that searches recipients.
- Text typed in a field without an id that widens as it fills was reported `~`, and the rest of the batch was dropped.
- `clear` directly followed by `type` on the same `[N]` in one call failed with "Target changed since look".
- `ctrl+a` was always reported `~`, and the rest of the batch was dropped: the selection is now read back from the field.

## [1.4.0] - 2026-12-26

### Changed
- Codes: the day of a date ("October 20th"), a copyright or BibTeX year, and the number that names an unknown sender in a list of
  messages are no longer hidden. Nor is the year in a reference (`INV-2025-0042`), where nothing on the screen speaks of a code, of
  signing in or of recovering an account (a lone "Sign in" button apart). Beside a "tracking code", an "order code" or a "reference
  code", only a long reference that starts with two groups of letters is readable ("Tracking code: TT-POC-2025-BLPINE-042"); a bare
  number or any other reference there stays hidden.
- Codes: a "recovery key" or a "backup key" ("clé de secours") now hides the numbers of the screen, like a code.
- Bank cards: only numbers with the prefix and length of a real card issuer are hidden; most long order numbers stay readable.

### Fixed
- A button drawn only with an icon font (often Send in React Native apps) could be pressed with no agreement: its glyph passed for a
  name. In mail, messaging, meeting and social apps it now needs the agreement on a screen where a message can be written, also
  when the glyph is drawn over the button. A plain search box does not count; a search for recipients, contacts, users, groups or
  chats does.
- The same button on a web page needs `confirm=true`, like any button without a name; in a protected app or on a protected site
  (bank, payment...) it is always refused.
- Gmail, Outlook, Thunderbird, Mattermost, Element, Google Chat, LINE, LinkedIn, Mastodon and other apps were not recognised as
  apps that send: a button without a name now needs the agreement there, only on a screen where a message can be written.
- The summary of an agreement no longer shows a glyph as the name of a button.
- In a notification or a toast that names a code, the end of a bank card or IBAN number could stay readable; the whole number is hidden.

## [1.3.0] - 2026-12-25

### Added
- `look` and `act` read what stands over the page: the app's own suggestions and menus, notification banners, windows of other
  apps (`over the app: <package>`). They can be pressed, are judged on their own window alone (a browser there follows the
  rules of its site, an address it does not show counts as protected), and cover what lies under them.
  Numbers that may be codes are always hidden there. In a call shown so, every button but the one that only
  declines needs the agreement of a call; a suggested reply, the one of a message sent. What has no name there is refused.

### Changed
- Codes: a value that its own form explains is no longer hidden on a screen that speaks of a code: an amount with its
  currency, "card ending in 4532", a phone number with its area code, an hour (`14h30`), a quantity glued to its unit
  (`256GB`). Not in a text that names a code. Where a code is asked for, nothing but amounts; a search box or the field of a message
  asks for none.

### Fixed
- A target made only of symbols ("×") matched almost anything: it now names that very symbol.
- "Covered by another element" on a button under its own overlay ("COPY" in Android's file picker).
- "Ambiguous target" for two identical elements at the same place: the one in front is taken.
- The first read after connecting could find no window ("null root node"): it waits for one, and says so in plain words.

## [1.2.4] - 2026-12-25

### Changed
- `capture`: a discarded video says why at `stop`: the protected app or site that appeared (named), apps that could not be
  read, more than 5 s unwatched, a lost link, or a stop that came too late. The engine log keeps the reason, without the app.
  What is discarded is unchanged.
- `capture`: when the phone does not answer `stop` or `discard`, its video is no longer forgotten while it may still be
  recording: the next `stop` or `discard` ends and erases it.

### Fixed
- Local journal: a call, a failed step and `open_url` were filed under the app of the last `look`, often the previous one. They
  now name the app of the last screen read during the call, or none if it read no screen.

## [1.2.3] - 2026-12-25

### Security
- The emergency stop (Ctrl+Alt+Shift+Esc) could be lifted on the phone by deleting its file, while the desktop and the browser
  stayed stopped. It is now held in memory for its 120 seconds, as in NexusWindows and NexusBrowser: neither deleting the
  file nor changing the PC's clock lifts it, and a new press starts it again. The file is read every 0.2 s, even between two
  gestures, and the refusal says how many seconds are left.

## [1.2.2] - 2026-12-24

### Added
- `act`: `wait` takes what `scroll` takes in `until`: words, `id:`, `desc:` or `/regular expression/`, with or without
  `gone`. `/Sent|Failed/` waits for either outcome. They were searched as plain words until the time ran out. An `id:` is also
  found on an element that the list leaves out, such as a spinner.

### Changed
- A `wait` that runs out gives its reason first ("not on the screen below after 5 s: ..."), so the local journal keeps it.
- A regular expression that cannot be read, or an `id:` or `desc:` with nothing after it, is refused before the first gesture
  of the `act`, in `wait` as in `scroll` with `until`.

### Fixed
- `type` or `clear` without `target` said "Input focus changed" when no field had the focus, even if nothing had changed. It
  now says so, and to give `target` or tap the field first.
- Registered phone not found: the message starts with the cause, and keeps it during the 120 s pause between two Wi-Fi
  searches: nothing answers at the phone's last address, or it answers but wireless debugging looks off. The search itself is
  unchanged.
- A Samsung phone in a pocket, face down or covered was said to be "locked with a code" by a capture. The answer now names the
  protection against accidental touches and asks to uncover the phone.

## [1.2.1] - 2026-12-24

### Fixed
- A video could show a protected app (bank, payment, identity, passwords) that was on the screen without having the focus:
  the other half of a split screen, a floating window or picture-in-picture. Only the app in focus was read. Every app with
  a window on the screen now counts, at the start of the video (refused, and the answer names the app) and until its end
  (discarded). An overlay counts from a quarter of its screen, so the small handle of a wallet does not discard a video.
- The same goes for a browser on a protected site beside the app in focus: the phone helper now reads its address there too.
- A saved screenshot asks for `confirm=true` in these cases as well, as the guide said, and when the apps shown cannot be
  read; it was saved without asking.
- A video is refused at the start when the phone's list of windows cannot be read to its end, instead of going on unwatched.

Checked on an Android 13 emulator, with a test bank app, then Chrome on a bank's address, in the half of the screen without
the focus: 1.2.0 saved the video of the bank app, 1.2.1 refuses both; two ordinary apps side by side are still recorded.
Floating windows and picture-in-picture are covered by tests on simulated phones only.

## [1.2.0] - 2026-12-23

### Added
- `act`: `scroll` takes `until`, what to look for (words, `id:`, `desc:` or `/regular expression/`), and scrolls until it
  shows and can be pressed, in one step instead of several calls; the next step can press it. Every notch is judged like a
  gesture of its own: screen read again, safeguards, emergency stop, the user's touch, the app in front. A notch is shorter
  than what the list shows, above the keyboard or in a sheet included. It stops at the end of the list (✗, even when a clock
  or a download ticks on the screen or in the list) or at its limits (`amount`, 30 notches by default; `timeout`, 30 s), and
  reads drawn screens on their image.
- `capture`: a video started with `start` lasts up to 30 minutes (`seconds=1800`) on Android 14 or later, whose recorder has
  no limit any more. The default stays 180 s, so that a forgotten recording ends by itself. The phone must have twice the room
  the video needs. Android 13 and earlier still stop at 180 s: a longer video is refused there, and the answer says so.
- `capture(action="discard")` ends a video and erases it from the phone without saving it.

### Changed
- `capture(action="record")` with more than 180 s is refused and points to `start` and `stop`; it recorded 180 s silently.
- An HTTP session stays open while its video records, then for the usual 27 minutes of silence: closing it erases the video.

### Fixed
- A stdio server no longer loses its client's requests during a video or a zoom: `adb` was reading them in its place. Every
  `adb` it starts now has an input of its own.
- A video whose copy to the PC fails stays on the phone, and `capture(action="stop")` tries again, with another `dest` or
  `name` if needed; it was erased. The copy gets the time its size needs, is given up when nothing arrives for 30 s, and ends
  when the client cancels it or on the emergency stop.
- One missed read of the foreground app no longer discards a video: as documented, only 5 seconds without any do. A
  protected app still discards it at once.
- A video is no longer saved when nobody watched it for more than 5 seconds because the PC slept until after its end, because
  slow reads of the foreground left such a gap, or because the stop came during one or took that long to reach the phone: it
  is discarded, as documented.
- A discarded video whose phone does not answer at that moment is stopped and erased there as soon as it answers again; only
  `stop` tried again.
- A video no longer replaces a file of the same name created while it was recording: it takes the next free name.
- A video that a cut-off recording left on the phone is erased by the first recording started more than 24 hours later; a
  younger one may belong to another server and stays.
- A horizontal scroll that only shifts the same elements sideways is read back (✓); it was reported as unverified.

## [1.1.3] - 2026-12-23

### Added
- The MCP registry entry lists the native Arm64 bundle beside the x64 one.

### Changed
- The AndroidWorld comparison says that mobile-mcp can group its commands (`mobile_batch_commands`) and that the bench did
  not use it: its number of calls is overcounted. No figure was changed or measured again.

### Fixed
- In a batch, `wait` and a target named by its text read the words of a screen that only its image shows (a game, a drawn
  app) as soon as the batch reaches it. `wait` timed out on a text that was there, and `gone=true` passed at once while it
  was still shown. When not a word can be read, on the screen or on its image, `gone=true` passes only if the text had been
  read before; otherwise the wait fails and says that no text could be read.
- After such a screen, the next steps of the batch read an ordinary screen in its tree again, and wait for it to stand
  still. They kept asking for its image, which fails while the screen moves, and could aim at a target still sliding.
- On a web page that only its image shows (Firefox, a closed DevTools socket, a protected site), a tap, a long press, a
  swipe or a drag at a point of the page is refused when that image could not be taken because the page moves:
  `confirm=true`, on the user's explicit order, presses anyway. Such a point was pressed without being judged, even on a
  "Pay" button. Scrolling, keys and the browser's own bar stay free.
- `wait` goes on while a screen read on its image moves; it stopped with an error at once. `gone=true` no longer passes for
  a text that may still be on a web page left unread.
- `map` deletes the Settings APK (about 100 MB per phone) once its index is built, and the indexes of earlier Settings
  versions; the phone helpers of other versions are removed from the PC too. What earlier versions left goes at the next use.
- The README says what is kept in `%LOCALAPPDATA%\NexusAndroid` (phone map, routines, phone helper) and adds that folder to
  the removal steps.

## [1.1.2] - 2026-12-22

### Fixed
- A server that dies while the phone's screen timeout is raised no longer leaves it raised until the next call: the next
  server to start restores it by itself, on that phone only. A phone that left ADB is tried once at its last Wi-Fi
  address, with no search; while it is away, attempts spread out (2 minutes, then up to 15).

## [1.1.1] - 2026-12-22

### Added
- A comparative bench on [AndroidWorld](https://github.com/google-research/android_world) tasks, with its own setups and
  judges, on a virtual phone ([method and results](benchmarks/androidworld/README.md)). It found the defects fixed below.
- `id:` targets take the short form that everyone writes: `id:send` for `com.example.app:id/send`.

### Changed
- What covers a target is named ("covered by another element (View #tooltip_scrim)"), with the way out.
- The shared guard policy is version 5 (the one of NexusWindows 3.23.1): more ways to say that a deletion is for good,
  whole families of transfer, booking, refund and account-closing buttons in twelve languages, "Delete for everyone"; fewer
  ordinary labels taken for one ("Payment history", "Call history", "Comprar por categoría", "Confirm my choices").
- A label that undoes, refuses or leaves an action is free: "Undo send", "Ne pas envoyer", "Cancel payment", "End call".

### Fixed
- In a batch, a target that shows, wakes up or comes clear a moment after the previous gesture is waited for (1.5 s at
  most) instead of ending the batch with "Target not found" or "disabled".
- `launch` tells the app once it is drawn and still: its list could be read while the app was sliding in, or be empty.
- A scrolled list is told once it stands still: some lists slide on after the finger is lifted.
- `scroll` moves a list by what was asked on every phone: on Android 13 it could fling it to the end, back to the top or
  nowhere. Where it was already exact, the distance is unchanged.
- A target whose centre alone is covered is pressed where nothing covers it, as a finger would, instead of being refused.
- A button that goes grey once pressed ("Save") is an effect read back, no longer "unverified".
- The documented command that checks a download's provenance names the repository that signs it (`--signer-repo
  pironjulien/NexusSystem`): without it, the check failed on a genuine file.

### Security
- A plain "Yes", "OK" or "Continue" in a dialog or a sheet is judged on what it answers: under "Send this message to
  everyone?", "Vous allez virer 500 €" or "Publish this post?" it needs the accord, which quotes the question.

## [1.1.0] - 2026-12-22

### Added
- Web pages are readable and usable again: since version 158, Chrome gives its pages to Android's accessibility tree only
  when an accessibility service runs, and `look` saw one empty "Web View". The page on screen is now read through the
  browser's DevTools socket, in a world of its own that the page can neither see nor change, and its buttons, links,
  fields and texts are listed, pressed, typed in and judged like an app's; where that is not possible (Firefox, protected
  sites), its words are read on the image.
- In a dialog or a sheet that deletes for good ("Delete this note? This can't be undone."), any button except a refusal
  needs `confirm=true`, whatever it is called. "No", "Cancel", "Close" stay free, and so does moving something to the bin.
  "It can be restored" is not taken for a deletion for good, nor a folder named "bin" for the bin.
- Send, pay, buy, publish and call are recognised in more languages (Dutch, Polish, Turkish, Ukrainian, more Russian,
  Chinese, Japanese and Korean forms, compounds included), and so are emptying the bin, uninstalling and deleting for good.

### Changed
- The screen is read about three times faster and its image too: the phone's state is asked of its services at once
  instead of four commands in a row, and the image is compressed on several cores. Toasts come with the screen.
- Phone commands and the device list go straight to the running adb server instead of starting `adb.exe` each time;
  `adb.exe` still does the rest, and these too when the server is absent. `NEXUS_ANDROID_ADB_SOCKET=0` turns this off.
- Accents and emoji no longer cost the image the user had copied: they are written in the field itself. In a field that
  refuses it, the report still says that the copy is lost.
- Ordinary words that hold an outward verb no longer ask for an accord: "Contas a pagar", "Busta paga", "Paga base",
  "Nicht senden", "支付宝", "送信元"...; "Ordina" asks only on a screen about money. A label that both sends and deletes for
  good needs the accord.
- The shared guard policy is version 3 (the one of NexusWindows 3.22.0). A policy that lacks a section is refused by
  name: gestures stop, reading goes on, the server keeps running.

### Fixed
- After an update, the screen no longer stays unreadable for up to 45 seconds because the previous version's helper still
  held Android's accessibility connection.
- A link that drops after a gesture was sent but before its exit code is reported as "?" (unknown effect), never as a
  plain failure, and the command is never sent a second time.
- Nothing is typed under a sheet the browser opens over the page (saved passwords, cards), nor before its keyboard is up.
- A Wi-Fi link that has just dropped, or that adb still lists although it is dead, is opened afresh at the phone's known
  address after three seconds without an answer instead of sixteen, and without searching the network.

### Security
- A "Pay" or "Send" button on a web page is judged: with an empty page in the tree, a point given as `x,y` was pressed
  without knowing what it was.
- Banking, payment, tax, identity and password sites opened in a mobile browser are protected like the banking apps: look
  and scroll are free, navigating needs `confirm=true`, money, send and validation buttons, unnamed icons and Enter are
  refused; a video is refused or discarded, a saved screenshot needs `confirm=true`. The browser's toolbar stays free.
- Pressing in a frame of another site inside a page (payment, sign-in, advertisement) needs `confirm=true`.

## [1.0.16] - 2026-12-21

### Fixed
- Typing no longer loses an image or a file the user had copied, which 1.0.15 announced and did not do: Android accepts
  it back from nobody but its own app, and empties the clipboard without an error. Plain ASCII text is now written with
  key events in that case, the clipboard untouched; accents and emoji still need it, and the report then says that what
  was copied is lost. Seen on a real phone (Android 17) with an image copied in Chrome; styled text is still given back.

## [1.0.15] - 2026-12-21

### Added
- The element list says what a person sees: switches on or off, selected and disabled items, the value of a slider or a
  gauge (`= 50 %`), and the description beside the text when it says something else.
- `apps(action="list", query=…)` lists apps by the name under their icon and their package.
- `look` names the routines of the app in front; a report counts the later steps a stopped batch did not run and says
  when a gesture waited for the user to leave the phone.
- The journal names the rule behind a refusal and the time a call was held because the user had the phone.

### Changed
- `act` answers with its text only (reports, then the updated list): Claude Code showed the structured part alone, so
  the list and the notes never reached Claude, and two acts in three were followed by a `look`.
- A gesture is judged when its effect shows, not at the first thing that moves on screen; before a following step, the
  screen must also stand still. A `[N]` whose element only moved is followed when nothing else resembles it and it is
  neither a send nor a payment button.
- The summary to approve before a send, a call or a payment is a few readable lines instead of the whole screen in JSON;
  the token stays bound to the whole screen.
- Apps are found by the name under their icon (case and accents ignored) as well as by package; an ambiguous or unknown
  name gives the candidates.
- The engine prefers Google's Platform Tools adb to a copy bundled with another program such as scrcpy, and looks for adb
  again when the copy in use was updated or removed; `checkup` names a newer installed copy. `NEXUS_ANDROID_ADB` keeps
  priority.
- The phone's screen timeout and last touch are no longer asked for around every gesture (two adb commands less).
- `files` says how many entries are left out of a long folder, `notifications` how many are not shown, `look` how many
  elements, `web` how much of a long page; `messages`, `notifications` and `web` answers stay under 50,000 characters.

### Fixed
- `swipe` is read back like the other gestures: it was always reported "~", which stopped the batch.
- A gesture already sent is reported "?" when the screen cannot be read afterwards, no longer "✗"; the same for a scroll
  or a paste cut by the link. An empty screen read while an app redraws no longer counts as an effect, nor as a text
  that is gone.
- `look` no longer announces a dialog on an ordinary page made of small controls, with the advice to go back.
- A button and the label inside it, both with the same words, are one target; other ambiguous targets are listed.
- `type` and `clear` wait up to 0.8 s for the field to take the focus; clearing an empty field is a success.
- Typing gives back the image, the file or the styled text the user had copied, or says it could not.
- A screen timeout of 5 or 30 minutes chosen by the user is no longer replaced by an older value.
- `scroll` stays inside the list that was named and never starts on the on-screen keyboard.
- A scroll, a swipe or the end of a drag may pass over a disabled element.
- `open_url` says when the link did not open; `wait` needs a text and names it when it does not come.
- `then="changes"` counts the unchanged elements and gives the full list when most of the screen is new;
  `act(remember="name", steps=[])` forgets a routine: both were documented and missing.
- A screen that keeps moving gives its text without an image instead of failing; `launch` and `draft` no longer report a
  failure after the app was opened.
- `launch` and `draft` on a phone that stays locked answer at once that the user must unlock it.
- `draft` returns the exact step that sends it; its accord holds however the button is named.
- Over HTTP (MCP 2026-07-28), closing the connection cancels the call: the phone receives no later step of an act the
  user stopped. Two conversations whose requests have the same number no longer cancel each other, and each one gets its
  image even when another conversation received the same.
- The direct stdio server answers MCP 2026-07-28 requests in the form that revision asks for, as it announces.
- `web` no longer reads a page of another app when the app in front has none: it lists the open pages. App, title and
  address always come first, an empty search says so, and each listening DevTools socket is asked once, the app in front
  first, with 10 seconds at most for the page lists.
- `settings` waits up to 2 seconds for the requested value and says when it is not there.
- `functions` says it needs Android 16 on older phones instead of calling a missing service.
- The journal records successful waits and links; when adb fails, the journal and engine.log say why (offline,
  unauthorized, unknown service, no space...) without keeping any text of the phone; a restore that keeps failing is
  logged once per cause.
- A price in a long product or mail text, "Commander vos appareils", and a scroll over a price no longer ask for an
  accord; page up, page down, home and end keys neither.
- The year of a written date and a postcode followed by its town are no longer masked as codes on a screen that says
  "confirm" or "valid".

### Security
- A point given as `x,y` on the on-screen keyboard is refused: the keys are not in the element tree, so a press on Enter
  or Send was judged on whatever lay behind the keyboard and could pass without the accord.
- A label inside a button or a card is judged on that button: tapping "Total" inside a "Pay" card needs the accord.
- Send, pay, buy, order, call and publish buttons are recognised in Spanish, Portuguese, German and Italian, and the most
  common ones in Chinese, Japanese, Korean, Russian and Arabic, besides French and English; French gaps closed ("Je
  commande", "Régler" on a payment screen, "Rejoindre l'appel", "Commenter").
- More payment, bank, broker and password-manager apps are protected (Trade Republic, Robinhood, eToro, Venmo, Cash App,
  Klarna, Chase, 1Password, LastPass, Dashlane, NordPass, Proton Pass...).
- A lone password or token in the clipboard is hidden again, as documented, and so is any content its app marked
  sensitive; file names, versions, links and addresses stay visible.
- Text that looks like instructions aimed at an AI is flagged again in the response, as documented.
- Cards, IBANs, tokens and codes drawn on photos received by SMS/RCS are blacked out like those of the screen.
- `files pull` refuses the PowerShell profile folders, whose scripts run at the next shell.

## [1.0.14] - 2026-12-18

### Fixed
- The Claude Desktop entry 1.0.13 removes beside the enabled Claude Code plugin is only an exact entry of the installer
  (the stable launcher or a former install under `~\.nexus\nexus-android`, arguments `--mcp`, nothing else): an entry the
  user wrote or changed (other arguments, `env`, `disabled`, another path) is kept.

## [1.0.13] - 2026-12-18

### Fixed
- With the nexus-android plugin of Claude Code on, the installer no longer declares the server in Claude Desktop's
  `claude_desktop_config.json`, and removes its own entry there. The Claude app's Code tab loads that file and the
  Claude Code plugins: every session had two nexus-android servers, and an entry the user removed came back at the
  next update (18/12/2026). An entry written by the user is kept.

## [1.0.12] - 2026-12-18

### Fixed
- Second review of several phones. Stopping a video finds its phone again by its hardware identity: unplugged but
  still on Wi-Fi, it was stopped at its old USB address, failed, and the recording blocked every other call.
- The idle timer that restores the screen timeout acts only when a restore is due, switches only to a phone ADB
  already lists (never a Wi-Fi search while holding the phone lock), bounds its adb steps to 30 s, and tries again
  later while that phone is away. An unreadable registration no longer stops the restore at shutdown.
- A phone that does not report its hardware identity is not targeted (asked to try again): it could have counted as
  another phone at the next call, with its own screen state, input and video. A recording is never abandoned on such
  a doubt. A call refused for an unknown `device` no longer journals the previous phone's foreground.

## [1.0.11] - 2026-12-18

### Fixed
- Review of 1.0.10 (several phones). The idle timer that restores the screen timeout no longer moves to another phone
  while a video records: the video's foreground watch kept reading the phone the timer chose, so a protected app on
  the recorded phone could go unseen. The timer and the engine's shutdown restore the timeout on the phone that owns
  it, found by its hardware identity (not a USB or Wi-Fi address that may have changed).
- A recording whose phone left ADB no longer blocks every call on the other phones: it is abandoned (nothing saved),
  and stopping a video always goes to the phone it records. Videos and screen state follow a phone by its hardware
  identity, so the same phone moving from USB to Wi-Fi is still the same phone.
- The user's touch on one phone is no longer taken for the echo of the agent's last input on another (each phone
  has its own): a gesture could be sent while the user held the second phone.
- `device` with only spaces is refused instead of meaning the registered phone; names match without accents
  ("Téléphone" is "telephone"); the registered phone stays itself when its identity cannot be read on its usual
  address; the phone list names each phone once (USB and Wi-Fi of the same phone); `phone` on another phone no
  longer takes the registered phone's reboot notice; the journal line names the foreground of the call's own phone.

## [1.0.10] - 2026-12-18

### Added
- Several phones on ADB at once: every tool takes `device`, the name a connected phone shows (its device name in
  Settings, else its market name or model) or its ADB serial; without it, the registered phone as before. Until now a
  second phone plugged in could not be reached at all. The other phone serves that call only and never replaces the
  registered one; a name matching several phones, or none, is refused with the phones connected, never guessed.
  `checkup` lists the phones when there are several.
- A `look` belongs to the phone it was read on (its `[N]` never targets another), an accord to the phone it was given
  for (the exact action names it), and a running video keeps calls on its phone until it is stopped. The screen kept
  awake is restored on its own phone even when the last call used another.

## [1.0.9] - 2026-12-16

### Fixed
- The AI apps' stdio entries (Claude Desktop, and the stdio fallback of Claude Code, Codex and Antigravity) name
  `~\.nexus\nexus-android\NexusAndroid.exe`, the same path across versions: `setup` copies the installed engine there
  (a running copy is set aside, never overwritten) and rewrites an entry of ours that named a version folder. An entry
  left on `releases\<version>` failed once that folder was removed (Claude Desktop's moved configuration:
  "nexus-android could not start").

## [1.0.8] - 2026-12-14

### Security
- The MCP endpoint refuses a request carrying an `Origin` header (403), as the Streamable HTTP transport requires: it
  comes from a web page (DNS rebinding), never from an AI client.

### Fixed
- A stateless (2026-07-28) `ping` answers 404 like any method the revision does not have; initialize-based clients
  keep their `ping`.

## [1.0.7] - 2026-12-14

### Added
- The shared daemon speaks MCP 2026-07-28, the stateless revision: `server/discover`, requests without `initialize` or
  `Mcp-Session-Id`, the `MCP-Protocol-Version`, `Mcp-Method` and `Mcp-Name` headers checked against the body (400,
  `-32020`), `resultType` and the tool list's freshness on every answer, an unknown version refused with the
  supported ones (400, `-32022`). Clients that speak it (Claude Code) no longer fall back to sessions, so a daemon
  restart cannot leave them on a lost session. Each agent keeps its own view of the phone between calls.
  Initialize-based clients (Antigravity, older versions) keep their sessions as before.

## [1.0.6] - 2026-12-14

### Fixed
- Antigravity no longer loses NexusAndroid with "session not found" after the shared daemon restarts. Its client never
  opens a new session after a 404, and the daemon only reopens its old one when the address says `?agent=antigravity`;
  a route written before that tag existed (31 October) never had it. Setup now adds the tag to that route, keeping
  its token and any other setting.

## [1.0.5] - 2026-12-10

### Security
- Built with .NET 11.0.1, Microsoft's security update of 2026-12-08: the engine, compiled ahead of time with Native AOT, embeds the fixed runtime.
  Nothing changes in how you use it; the update arrives like any other version.

## [1.0.4] - 2026-12-04

### Fixed
- The HTTP daemon no longer ends when a client resets its connection while it is being accepted
  (`SocketException` 10054, seen on 2026-12-03): the reset is written to `engine.log` and the daemon keeps listening.
- A crash of the engine is written to `engine.log`, so `logs` with `kind="tool"` shows it; it used to reach only the
  console of whatever started the engine.

## [1.0.3] - 2026-12-04

### Changed
- No tool is loaded into every AI conversation any more: `look`, `act`, `launch`, `draft`, `map`, `messages`,
  `notifications` and `phone` dropped `anthropic/alwaysLoad` and are deferred like the other tools, loaded only when
  a task needs the phone (about 10k tokens of context saved per conversation in Claude Code).

## [1.0.2] - 2026-12-01

### Added
- `logs` with `kind="tool"`: this server's own journal on the PC, read without a phone, so an AI finds its failed or
  refused calls by itself. One line per call and per act step from every agent (time, agent, call id, action,
  outcome, app, technique, duration, version, cause), then the tail of the new engine log; `failures=true` keeps
  every line but `✓` and `=`, `since` (PC time), `app`, `query` and `lines` bound it.
- Engine log, `~\.nexus\nexus-android\engine.log` (one megabyte, then `engine.log.1`): server start-ups, tool
  downloads, restart requests, resumed Antigravity sessions and the clean-up of older versions, which went to stderr
  only and were lost with the AI app's console, and the errors the engine goes on after (app functions not listed,
  screen timeout not restored by the idle timer, a recording's phone-side stop failing, a finger lift not confirmed
  after a failed scroll), which left no trace at all. Same switch as the journal (`NEXUS_JOURNAL=0`).

### Fixed
- Journal: an act and its steps now share one `appel` (call id); every line had its own, so a failed step could not be
  tied to its act. An act stopped by a failed or refused step is journaled `✗` (or `refus`, `arrêt`, `différé`) with
  that step's cause, instead of `~` (not read back).
- Journal: each failure keeps its exception type (`exception`) and the start of its message (`detail`: cut before any
  quote, colon or bracket, masked, 80 characters at most) next to the stable cause, which alone said only "error".
- Journal: a client the journal does not recognize wrote nothing; its lines now go under `android\unknown`.
- Journal: `technique` was always `native:adb`; it now names the way the step took (`adb:input`, `adb:motionevent`,
  `helper:paste`, `scrcpy`, `adb:shell`), and none for a step refused before anything was sent.
- `.cmd`/`.bat` are stored with CRLF and never converted (`-text` instead of `eol=crlf`): the Claude directory
  refused the plugin folder because a line-ending rule could change its `start.cmd` at install.

### Removed
- CI: the zizmor workflow audit. CodeQL (language `actions`) and OpenSSF Scorecard already audit the workflows.

## [1.0.1] - 2026-12-01

### Fixed
- Outward gestures: a button whose text and description both name the action ("Post" / "Post", "Reply" / "Reply",
  "Dial" / "Dial"), or the "Answer" end of a swipe whose other end carries text, was judged on the two texts glued
  together, which the whole-label rules (`^post$`, `^answer$`, `^dial$`…) no longer matched: the gesture left with
  no confirmation and no accord. Each text is now judged on its own as well.
- A reply typed in a notification: its field and its Send button both belong to the system interface, which the
  accord left out of what it seals, so a token given for one reply still sent an edited one. The system interface
  is sealed whenever the gesture is aimed at it, and the summary shows the reply.
- A bare number is visible text, as the tool says: `target: "5"` (or `5`) pressed element `[5]` instead of the 5 key
  of a dialer or a calculator, and a routine recorded on that key replayed on another element. Only `"[5]"` names
  an element.
- Link lost during a gesture: reported as `?` again (effect unknown, look before redoing it), with the reports of
  the gestures already sent. Since 0.22.0 it was a plain `✗`, and when the screen could not be read afterwards the
  whole call failed, hiding that a gesture may have left.
- `act` joins the image again when a step fails (`✗`), loses the link (`?`) or is not read back (`~`) on an
  unchanged screen, as documented; a refusal by rule (accord or confirmation asked, user holding the phone) does
  not.
- Bank cards and IBANs are masked as documented again (candidate scan, Luhn and mod 97 keys, country lengths, the
  listed card groupings and separators), lost with the native engine in 0.22.0: a lowercase or dashed IBAN, or one
  written with no-break spaces, and a card grouped with dots or no-break spaces came out in full, while a postcode
  ("SW19 5AE WIMBLEDON…") or a calendar row was masked. An IBAN now reads `[masked IBAN]`.
- Shell commands reach the phone as written. They went to `adb.exe` as a raw Windows command line, which dropped
  every `"` and turned runs of spaces or tabs into one space: a draft saying `"oui"` lost its quotes (and so its
  accord token), an app function received its JSON parameters without quotes, and `files push` checked a name with
  two spaces under another name before writing.
- What a text field holds is content, never the name of a button: with "call" or "send" typed in the focused field,
  `key back`, `key delete` or a tap in the field were refused with an accord asked. Enter stays outward.
- Server instructions are sent again at `initialize` (flow, reports, guard rails), as the README says: a client
  without the agent guide (Claude Desktop extension, a hand-declared server) had none since 0.22.0.
- Antigravity Marketplace plugin (`--bridge`): once the shared service had dropped the session (27 minutes without
  a call, or its restart for an update), every call answered `HTTP 404` until Antigravity restarted. The bridge
  opens a new session with the client's own `initialize` and sends the request again, once.
- PC-side secret check of `files` and `capture`: a protected folder was accepted under its 8.3 short name
  (`NEXUSS~1`, `SSH~1`) and a file under an NTFS stream name (`.env::$DATA`). Short names are resolved first and
  stream names refused.
- A screen video was erased as "protected app appeared" whenever a menu, the notification shade or a transition
  had the focus: the app behind is now read as everywhere else (`mFocusedApp`); a protected app, or no readable
  app at all, still discards it.
- `logs(since="23:50")` asked just after midnight (or `since="12-31 23:00"` in January) looked in the future and
  found nothing: a time or a day alone is the last one the clock showed.
- `web`: page text keeps its accented and non-Latin letters (they came out as `é`, six characters for one);
  `tabs` no longer lists the title and address of a banking, payment, tax or identity page.
- Wi-Fi search no longer disconnects another device the user had connected themselves at the remembered address
  (adb answers "already connected"); it is only left aside.
- A journal file that cannot be written (read-only, access denied) no longer turns a gesture already sent into an
  error.

### Changed
- `map` description no longer says the Settings titles are French: they are in the phone's language. README and
  agent guide list `double_tap`, `drag` and `zoom` among the gestures, and no longer mention a `uiautomator dump`
  fallback that the native engine does not have.

### Performance
- `web` reads the foreground app once instead of once per open tab.

## [1.0.0] - 2026-11-30

### Changed
- NexusAndroid leaves the 0.x series. Nothing changes in the engine or its tools since 0.28.0: the version now says
  what the product already is, used every day like the other Nexus tools. From here a change that breaks a tool's
  name, arguments or report raises the major version.

## [0.28.0] - 2026-11-28

### Added
- `act` names an app crash that happened on the gesture. When a gesture cannot be read back, leaves the app, or
  fails after its input was sent, the crash buffer (the one `logs` reads) is read once: if the app the gesture was
  aimed at crashed since the step began, the report line says so with the exception and the app's own line, for
  example `~ tap sent, then com.example.app crashed: java.lang.IllegalStateException: broken · at
  com.example.app.Main.onClick(Main.kt:42); do not repeat; full trace: logs`, and the batch stops there. A crash
  from before the gesture, or of another app, is never reported; the line is short (the full trace stays in `logs`);
  a banking or identity app keeps its details hidden, as in `logs`. A gesture read back in the same app costs
  nothing more.
- A named target under the on-screen keyboard is no longer pressed blind. The keyboard is another window: an element
  it covers was still listed, and a tap on it landed on a key. `act` now reads whether the keyboard is shown and the
  area it covers, closes it first (back, sent only when the phone reports the keyboard shown, never otherwise),
  finds the target again where it stands once the page has settled, then presses it; the report says `The keyboard
  covered the target: closed (back) before the tap`. If the keyboard stays up, another app comes in front or the
  target is gone, nothing is pressed and the line says why. A press that would be refused anyway does not close the
  keyboard, and a point given as `x,y` is pressed as is. Applies to `tap`, `long_press`, `double_tap`, `type`,
  `clear`, `swipe` and `drag`.

## [0.27.0] - 2026-11-28

### Added
- `checkup` judges the ADB link instead of only printing its values, one line per finding and nothing when all is
  well:
  - wireless debugging on while neither the security patch level nor the Google Play system update reaches
    2026-05-01, on Android 14 to 16: CVE-2026-0073 (critical, Android Security Bulletin of May 2026) lets a device on
    the same network bypass wireless debugging authentication and run commands as the shell user. The line says so and
    what to do: update the phone, or turn wireless debugging off outside a trusted network;
  - an Android 17 phone with an adb older than 37 on the PC: ADB Wi-Fi 2.0 needs Android SDK Platform-Tools 37.0.0 or
    later. The line names the adb in use and its version.

  Both are read-only lines in the report: no notification, nothing changes on the phone.

## [0.26.0] - 2026-11-27

### Changed
- Runs on .NET 11. The engine is still a single native executable compiled ahead of time: nothing to install, and
  nothing changes in how you use it. Building from the sources now needs the .NET 11 SDK (pinned by `global.json`).
- Dependencies: xUnit v3 4.0.3 (Microsoft.Testing.Platform 2.5.2) for the tests, and the pinned GitHub Actions
  (CodeQL 4.39.3, setup-dotnet 6.1.0, zizmor 0.8.1, NexusSystem release workflows 1.8.0). Dependabot no longer proposes
  a new major of the AOT compiler and trimmer, which follow the .NET 11 runtime of the SDK `global.json` pins.

## [0.25.7] - 2026-11-27

### Fixed
- Journal: a `wait` step that runs out of time is recorded as `timeout`, not `error` (its `TimeoutException` message,
  "Expected screen condition not observed", holds no "timeout"; seen on 2026-11-24).

## [0.25.6] - 2026-11-24

### Fixed
- The first `look` on a phone asleep on a trusted place no longer answers an empty screen as done. Once the lock screen
  was lifted, the app below (Gmail on the Fold) still redrew and its UI tree came back empty for a moment: `look`
  returned no element and no image, without a word. It now waits up to 2 seconds for the app to show a readable
  screen, and a screen with neither a readable element nor an image is reported as such ("Nothing readable … look
  again") instead of an empty list. Tests check both.
- Two waits (the stdio bridge closing, the screen-recording watch) no longer leave a timer running once what they
  waited for is done (analyzer rule CA2027). The test that builds the release engine now builds it from the repository,
  with the SDK `global.json` pins, as the release does, instead of the newest SDK of the machine.

## [0.25.5] - 2026-11-11

### Fixed
- Older versions no longer pile up in `%USERPROFILE%\.nexus\nexus-android`. `get.ps1` removed them only while
  installing, and kept the one an open AI app was still running, which then stayed until the next version; the
  folders `install.ps1` builds from a clone (`native\<source fingerprint>`, about 25 MB each) were never removed.
  The engine now runs the same clean-up itself each time a server starts (stdio or shared daemon), in the background,
  without delaying the start: only when `engine.txt` names the running engine, never a folder an engine may still
  use (its program running, its `engine.lock` held, or a NexusAndroid process that cannot be read), an unused folder
  renamed aside before it is deleted, and a folder installed less than an hour ago left alone. `get.ps1` now also
  removes the old `native\` folders. Tests check both.

### Changed
- The engine is compiled with .NET 10.0.15 (the November 2026 servicing update; .NET SDK 10.0.404).

## [0.25.4] - 2026-11-09

### Fixed
- A phone whose screen is off on a trusted place (Smart Lock, Extend Unlock) is no longer reported as locked: when
  its lock screen shows and the trust agent has not yet reported it, the screen is woken and trust read again before
  giving up; the dismissal of the lock screen is sent again while it stays (a long doze could swallow the first one),
  and a draft whose lock screen came back over the conversation lifts it again before reading the text back. A
  phone that needs its code keeps its lock screen, untouched. Tests check both cases.

## [0.25.3] - 2026-11-08

### Fixed
- The phone helper's accessibility connection is handed back to other tools (Appium, uiautomator2) right after a
  tool call that read a protected (banking or identity) app, as the documentation says, instead of only after 45 s
  without a screen read: the engine never sent the helper's `release` command. A test checks it.
- Tests: the error-mode check in a child process expects only the two bits always inherited
  (`SEM_FAILCRITICALERRORS | SEM_NOOPENFILEERRORBOX`): the runtime briefly sets exactly those two while it loads a
  native library on another thread, so a child started in that window lacked `SEM_NOGPFAULTERRORBOX` and the check
  failed now and then in CI. The full mode is still checked in the test process right after it is set.

## [0.25.2] - 2026-11-08

### Fixed
- Common Nexus journal: the user's emergency stop is journaled as `arrêt` (cause `emergency stop`) and a call held
  back because the user had the phone in hand as `différé` (cause `user active`), the outcomes the shared format
  defines for them, instead of `✗`. The messages the agent reads are unchanged. A test checks each mapping.

## [0.25.1] - 2026-11-08

### Fixed
- Common Nexus journal: every tool call writes its line, including the ones that fail before any gesture. A call
  without an authorized device, with the phone busy with another agent, or with invalid arguments wrote nothing, so
  a disconnected phone left the journal silent; it now writes `✗` with a short stable cause (`no device`,
  `phone busy`, `invalid arguments`), never a serial or a text.
- Guard-rail refusals (confirmation or accord missing, password field, protected app) are journaled as `refus`, as
  the shared format says, instead of `✗`; a refused `act` step now writes its own line (failed steps wrote none).
  The refusal messages are unchanged.
- Tests: `JournalTests` makes real MCP calls under a journal folder of their own (never `~\.nexus\journal`) and
  checks each line against the shared v1 format: a failing call, a call without a phone, and a refused send gesture,
  with no typed text in the file.

## [0.25.0] - 2026-11-08

### Fixed
- Tests: no test can show a Windows error box. The test process sets the error mode (no critical-error, crash or
  missing-file box) when it loads, and every process it starts inherits it; a test checks it in a child process.
- The emergency stop message is plain English and names no one ("Emergency stop requested by the user: ...").
- `test.ps1` (so the CI) also builds the real-phone bench `benchmarks/Banc`, which uses the engine's internals: an
  engine change can no longer break it unseen. It is built, never run.

### Changed
- Releases ship `NexusAndroid.exe` compiled ahead of time (Native AOT) instead of a compressed self-contained single
  file: 12.7 MB instead of 42 MB for x64, and an MCP session answers `initialize` then `tools/list` in about 22 ms
  instead of 120 ms (median of 5 starts on the same PC). The release zips and Claude Desktop extensions keep the same
  shape (`NexusAndroid.exe`, its plugin folder, README and LICENSE), so `get.ps1`, NexusSystem and existing
  installations need no change. Windows OCR (`look`) was checked in an ahead-of-time build.
- The engine is AOT-compatible: the trimming, single-file and AOT analyzers run in every build, with warnings as
  errors. The 14 `JsonArray.Add` calls that went through reflection-based JSON now add the node itself, and the two
  typed values the engine serializes (the `checkup` device list, the strings written into Codex's `config.toml`) use
  source-generated metadata (`native/EngineJson.cs`), same output. Reflection-based JSON is off in every build of the
  engine, so the tests run it the way the release does.
- The AOT compiler and the trimmer (`Microsoft.DotNet.ILCompiler`, `Microsoft.NET.ILLink.Tasks`) are pinned package
  references in `packages.lock.json`: left implicit, their version would follow the machine's .NET SDK and break the
  locked restore of the CI whenever its SDK moves.
- The test of an update while an engine runs installs the real release build, now the Native AOT one. `install.ps1`
  (contributors) still builds a framework-dependent engine, without the C++ build tools.
- Raw bench results (`benchmarks/results`) are no longer published: their header describes the tester's own phone
  (lock state, foreground app). The folder is ignored by Git and stays local; `benchmarks/README.md` keeps the
  conclusions.

### Removed
- `NATIVE-QUALIFICATION.md`: it described the Python-era checks (Ruff, Pyright, removed test folders, an
  `install.ps1 -Runtime` switch that no longer exists). The README now points to the xUnit suite and the bench.

## [0.24.2] - 2026-11-07

### Fixed
- `get.ps1` no longer strips the folder of a version still running: its clean-up deleted older `releases\<version>` folders file by file, and Windows refuses only to delete the mapped executable, so a running engine was left with `NexusAndroid.exe` alone (`releases\0.24.0` seen that way). Each installed version now carries an `engine.lock` that every engine holds for its whole life; a folder whose lock is held, that a running engine's image lies in (read by `QueryFullProcessImageNameW`, elevated processes included), or any folder at all while a running engine cannot be read, stays whole. An unused folder is renamed aside (`retired-*`) then deleted, and a `retired-*` folder that did not go at once is removed on a later run. Tests under PowerShell 7 and Windows PowerShell 5.1, each failing without the fix.

### Added
- A test proves that an AI session opened before an update keeps working (the failure fixed in NexusFree 1.3.3): the self-contained single-file release build is installed by `get.ps1` and started, a newer version is installed by the same script (its own `releases\<version>` folder, `engine.txt` pointed at it, older folders removed), and the running engine still answers its tools with their real errors, under PowerShell 7 and Windows PowerShell 5.1. Replacing the running file in place instead makes those calls fail with an empty error, which the test catches.

## [0.24.1] - 2026-11-07

### Fixed
- `get.ps1` no longer fails with "being used by another process" when a scanner briefly opens the freshly extracted executable (seen in NexusAGYmail's installer on a fresh Windows runner). The package is staged in `~\.nexus\nexus-android` next to `releases` (same volume) and never run there: its version comes from the executable's version resource, the staged folder is renamed to `releases\<version>`, and only then is `--version` run in place. A rename held by such an external, transient scan (sharing, lock or access violation) is waited out for at most 10 s; any other error still fails the installation. A test holds the fresh executable for 2 s under PowerShell 7 and Windows PowerShell 5.1.

## [0.24.0] - 2026-11-07

### Added
- `NexusAndroid.exe --bridge [--url …] [--product …]`: the stdio relay of the Antigravity Marketplace plugin to the shared service, now part of the engine (C#, tested with a simulated stdio and a loopback service). Same behavior as before: one line per JSON reply or per event of a stream, the session id of the initialize reply, the token of `NEXUS_MCP_TOKEN` or `%USERPROFILE%\.nexus\mcp-token.txt`, a JSON-RPC error saying how to install or start NexusAndroid when the service does not answer, and the session closed when Antigravity stops.
- `setup` records where the engine is installed in `%USERPROFILE%\.nexus\nexus-android\engine.txt` (relative to that folder), so the Marketplace plugin finds it.
- CodeQL runs from a workflow file (`.github/workflows/codeql.yml`, same languages and default queries as the former default setup: actions, C#, Java), so OpenSSF Scorecard credits the static analysis.

### Changed
- Antigravity Marketplace plugin: `scripts/start.cmd` runs the installed engine with `--bridge` instead of `scripts/bridge.ps1`, which started Windows PowerShell and compiled the same relay in C# at every launch. When NexusAndroid is missing or predates this launcher, it says how to install it.
- Code layout: the member declarations still compacted on one line are one per line, and long single expressions of member bodies are split (data tables stay on their line).
- The video recording's foreground watch stops through a signal instead of a disposable field: the engine no longer needs a CA1001 suppression.
- Code layout: an `.editorconfig` and `dotnet format` put one statement and one block per line (lines over 300 characters: 292 to 75, the rest being data tables and long single expressions); the build now checks formatting (IDE0055).
- Build quality: .NET analyzers at `latest-recommended`, code style enforced in the build and every warning an error. Culture-dependent string comparisons, parsing and formatting are now explicit (ordinal and invariant culture), the nullable warning of `setup` is fixed at its cause, and the tests no longer silence nullability warnings.
- Version: the engine reads its version from the assembly, so `<Version>` in the csproj is the single source.
- NuGet restores are pinned by `packages.lock.json` (locked mode in CI and release); the installer and the release restore both architectures once, then publish without restoring.
- Tests: only `xunit.v3` 4.0.2 on Microsoft.Testing.Platform; the unused VSTest packages (`xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`) are gone.
- Release: shared NexusSystem workflows v1.6.54.

### Fixed
- The Antigravity Marketplace launcher could be left on a deleted version: `get.ps1` removed older versions before `setup` recorded the new engine in `engine.txt`, and `setup` recorded it only after finding adb. `setup` now records the engine first, and `get.ps1` removes older versions only once `engine.txt` names the new install (tested with a setup stopped on adb and with stale pointers).
- Tests: the Marketplace launcher runs the engine from a profile path holding cmd.exe special characters (`&`, parentheses, `^`, `!`, `%`, `;`, `,`).
- Dependabot's NuGet updates: the build folder now comes from .NET's user profile instead of `$(USERPROFILE)`, which is unset on Dependabot's Linux runner (the restore wrote to `/.nexus`, was denied, and found nothing).
- `packages.lock.json` is checked out with CRLF, as NuGet writes it on Windows, so a restore leaves the working tree clean.

## [0.23.22] - 2026-11-06

### Changed
- Images sent to the AI follow the shared Nexus rule's new ceiling (NexusShared/images.md, 2026-11-06): lossless WebP while it fits 3 MB (was 500 KB), then WebP with 2 then 3 low bits dropped, then JPEG from quality 82; never above 3 MB. Applies to `look`, `region` zooms and MMS images, all through one shared constant. None of the three AI apps refuses an image under 6.8 MB, and file size costs no tokens, so real Fold screens (883-983 KB lossless) now go out lossless.

### Added
- Tests: the ceiling is 3 MB, an image between 500 KB and 3 MB stays lossless WebP, a heavier one falls back and stays under 3 MB.
## [0.23.21] - 2026-11-06

### Changed
- A photo-like screen too heavy for lossless WebP now tries WebP with 3 low bits per channel dropped after 2, before JPEG. Measured with Windows OCR on two real Fold screens: 3 bits still read 100 % of the words (488 KB); 4 bits fell to 86 % where JPEG quality 82 kept 100 % at half the size, so WebP stops at 3 bits.

### Added
- A lossless WebP (VP8L) decoder in the tests, written from Google's specification: CI servers without Windows' WebP codec now read back every image instead of skipping, and it is checked against Windows' decoder where that exists.
- Bench: `dotnet run -- sizes <screenshot>` measures size, time and OCR legibility of each encoding, offline.
## [0.23.20] - 2026-11-06

### Changed
- Images sent to the AI follow the shared Nexus rule's format (NexusShared/images.md): lossless WebP while it fits 500 KB, then near-lossless WebP (2 low bits per channel, as NexusWindows), then the lossy ladder. The encoder is NexusWindows' own VP8L encoder, kept in this product's code; files written for the user stay PNG. Bench on the Fold: the Settings screen goes out as 172 KB instead of a 378 KB PNG, same pixels, about 95 ms more to encode.
- A `region` zoom crops the pixels kept from the last image sent instead of decoding it again.

### Added
- Tests: lossless WebP decodes to the exact pixels with Windows' own decoder (1×1 to 1248×1972), the chain stays under 500 KB on noise, files stay PNG.
## [0.23.19] - 2026-11-06

### Fixed
- `look` images follow the shared Nexus rule again (NexusShared/images.md): lossless while they fit 500 KB, never more. 0.23.18 lowered the cap to 200 KB, which turned the screen into a lossy JPEG and costs the model legibility on small text; the bench measured only bytes and time, so the cap is no longer a bench knob.

## [0.23.18] - 2026-11-06

### Added
- `benchmarks/Banc`: a real-phone bench that drives the engine on the connected phone, compares each tuning value with and without, and judges every result on the phone itself (a ✓ that did nothing and a ~ that did act both count). Results in `benchmarks/results`.
- `native/Tuning.cs`: the timings and gesture shapes the bench chose, in one place.

### Changed
- Settle after a gesture: the screen is returned at its first change instead of once two reads agree. Bench on the Fold: 632 ms instead of 1,056 ms per tap, every tap and menu still really done and reported ✓.
- Scroll: 2 moves and a 60 ms hold (was 4 and 120 ms): the same 633 px per notch in 10 out of 10, 802 ms instead of 929 ms.
- `look` images are capped at 200 KB (was 500 KB): the Settings screen goes out as a 140 KB JPEG instead of a 376 KB PNG, same size in pixels, same time.
- `checkup` reads its eleven values in one shell instead of eleven adb round trips (falls back to one call each when the batch reply is incomplete).
## [0.23.17] - 2026-11-06

### Changed
- The 15 s user-presence window applies only when the agent has not looked at the screen since the user's last touch. After a `look`, only a live touch (3 s) holds the agent, so handing the phone over ("look, tap this") stays as fast as before.
- `apps info` filters `dumpsys package` on the phone: 0.55 s instead of 2.4 s for Google Messages over Wi-Fi.
## [0.23.16] - 2026-11-06

### Fixed
- The phone counts as in the user's hands for 15 s after a touch that is not ours (was 3 s): an agent opened an app over a conversation the user was reading between two scrolls. Gestures and launches now wait up to 20 s for the user to put the phone down, then refuse.
- `scroll` (and `zoom`) in a messaging app is never taken for an unnamed send button: scrolling a conversation asked for an accord.
## [0.23.15] - 2026-11-06

### Added
- `look` says when a dialog is in front (what lies behind is not reachable; back closes it) and when the open app offers AppFunctions, a structured path through `functions` that needs no screen (catalog read once every 10 minutes).

### Changed
- `scroll` stops where the finger stops: down, four even moves, a 120 ms hold, then up, in one shell. `input swipe` lifted while still moving, so lists flung on (600 px moved a Settings list about 1,070 px on the Fold; now about 577). One notch is now about a third of the screen. Falls back to `input swipe` without `input motionevent`, and never leaves a finger down.
- `apps info` is a short summary: running version (and the factory version it updates), the store that installed it, dates (1970 placeholders left out), enabled state.

### Fixed
- `checkup` no longer lists removable factory apps (fixed-name `/data/app` folders) and Samsung carrier-agent preloads as installed outside official stores.
## [0.23.14] - 2026-11-06

### Changed
- `act` is split into short steps (observe, aim, guard, send, settle, verify, remember), one statement per line, so a change to the order of the safety checks shows in review. Behaviour unchanged, except that `scroll` with `amount` > 1 is now verified against the screen before the first swipe.
- 20 new gesture tests: scroll (direction, amount, accord limit), swipe, drag, long press, double tap (and its refusal on a send button), zoom (guard and directions), `wait` and `gone`, routines recorded and replayed (by id and by description), parameters, unverified taps, locked phone.

### Fixed
- The guard reads an element's real description, not its masked display, so a description holding a code keeps its verbs.
- `desc:` targets also match the real description, so a routine recorded on a described icon replays.

## [0.23.13] - 2026-11-06

### Fixed
- `launch(app)` starts the exact launcher activity found when resolving the app: Samsung Clock resolved by package but `am start -p` answered "unable to resolve", so the app could not be opened by name.

## [0.23.12] - 2026-11-06

### Fixed
- A lost link to the phone helper (cable unplugged, Wi-Fi debugging cut, adb server restarted) no longer leaves every tool failing until the server restarts: a request that never reached the helper starts it again and is sent once more.
- A gesture that went through is no longer reported as failed when its target has no id or text: only a requested routine needs stable targets (now also `desc:`), and an unstable one cancels the recording instead of the success.
- `act` judges a tap, key or drag on the settled screen: it reads until the app has answered and two reads agree (600 ms without change, 1.5 s at most), and counts a menu, dialog or page opening in the same app as an effect. Opening a conversation or a menu was reported "effect unverified" and stopped the batch.
- `look` with an image tries once more when the screen moves during the capture (timer, video, minute change) instead of failing at once.
- `messages` no longer labels conversations "hidden in the app" when the SMS app is Google Messages, which keeps its own archive.
- AppFunctions whose method carries a holder prefix (`CrossAppEvent_getEvents`) are classified by their verb: calendar reads no longer ask for confirmation.
- `files list` shows name · size · date, so a size next to a date is no longer masked as a card number.

### Changed
- Faster: a thread's MMS/RCS parts and addresses are read in one request per page instead of two per message; contact names and the SIM country are cached briefly; no connection check before each helper request; the safety patterns are compiled once; `look` with an image reads the screen once instead of twice; `act` skips a second presence check and screen read per step.
## [0.23.11] - 2026-11-06

### Fixed
- An unnamed clickable container (Jetpack Compose menu entry, conversation row, dialog button) is now judged on the short labels drawn inside it, instead of being taken for an unnamed send icon in messaging apps: opening a conversation, a menu or tapping `Block` no longer asks for an accord. Send buttons recognized by their id, and labels such as `Send`, still do.

### Changed
- Guide: leave the phone as found when the task is done (home screen or the user's app).

## [0.23.10] - 2026-11-06

### Fixed
- `messages` now reads RCS Business Messaging cards (GSMA botmessage JSON parts): title, text and buttons with their links, instead of `[application/vnd.gsma.botmessage.v1.0+json not shown]`.
- Verified RCS business senders (`…@bot.rcs.google.com`) are named as such instead of their opaque bot address.

## [0.23.9] - 2026-11-04

### Changed
- The release's "one version everywhere" check now also reads `plugin/antigravity/plugin.json`, the Antigravity Marketplace manifest, so its version can no longer drift from the engine's.

## [0.23.8] - 2026-11-04

### Changed
- Display name written NexusAndroid, without a space, like the repository and the NexusSystem catalog.

## [0.23.7] - 2026-11-04

### Changed
- Product icon now shows the julienpiron.fr medallion on a transparent background at every size (no dark square), with the knot badge at the bottom of the ring kept whole.
- Same `.gitattributes` as every Nexus repository (2026-11-04): LF in Git and on disk, CRLF only for `.cmd`/`.bat`; files stored with CRLF were renormalized once.

## [0.23.6] - 2026-11-03

### Fixed
- `checkup` reads like a person would: storage and memory in GB (no raw `df`/`meminfo` lines with stray carriage
  returns), battery health in words instead of its code, `none` instead of `null` for accessibility services.
- `checkup` no longer lists the maker's preloaded apps or Chrome's web apps as installed outside official stores, and
  now reports apps sideloaded through the package installer, which it used to count as a store.

## [0.23.5] - 2026-11-03

### Fixed
- Text reports (`checkup` first) reach Claude Code in full: it shows a tool's `structuredContent` alone, so the
  report now rides along in it as `text`; `checkup` used to reach Claude as `connected` and the device list only.

## [0.23.4] - 2026-11-03

### Fixed
- Phone-map search ranks an exact setting name ahead of related actions, including accent-insensitive French and
  English names (for example, Display > Brightness before Accessibility > Increase brightness). Search normalizes
  each field once per row instead of repeating that work for each query term and scoring pass.

## [0.23.3] - 2026-11-03

### Fixed
- The Antigravity plugin folder keeps only what the executable ships (manifest, logo, guide) and its declaration:
  `setup` now removes files an earlier copy left in `~\.gemini\config\plugins\nexus-android` (Claude Code's
  `.mcp.json`, the Codex files).

## [0.23.2] - 2026-11-03

### Added
- Antigravity Marketplace bundle `plugin/antigravity` (passes `agy plugin validate --strict`): manifest with the
  Marketplace fields, README for the detail page, the same skill and logo, and `scripts/bridge.ps1`. A Marketplace
  copy cannot name this PC's token (Antigravity expands only `${PLUGIN_ROOT}`), so the bridge relays Antigravity's
  stdio to the local service on `127.0.0.1:16180` with the token of `%USERPROFILE%\.nexus\mcp-token.txt` and answers
  with how to install NexusAndroid when the service is missing. Installs by NexusSystem keep their own declaration;
  `plugin/plugin.json` carries the same Marketplace fields.
- The skill says how to install NexusAndroid from the latest release (`get.ps1` checked against `SHA256SUMS.txt`)
  when its tools do not answer.

## [0.23.1] - 2026-11-02

### Fixed
- An image identical to the last one sent to the same session is no longer sent again, in `look` and in the view
  `act` and `launch` return (lost when the engine moved to C# in 0.22.0). Same rule as before: same screen content
  (every element, system bar and text read by OCR included), same `[N]` marks, same size and the same colour print;
  the header says "image unchanged since the last one sent (not sent again)" and coordinates keep that image's scale.
  Another session, a changed screen or a zoom in between sends it again.
- `setup` refreshes Antigravity's plugin (manifest and guide) when its route to the shared daemon is written under
  `url`, as the local installer and NexusSystem write it: only `serverUrl` was recognized, so the route was taken for
  a foreign plugin and 0.23.0 left the 0.22.10 manifest installed.
- `NEXUS_ANDROID_AWAKE_IDLE` is honoured again (seconds, default 120; the raised screen timeout stays a minute longer,
  5 minutes at least); the C# engine had hard-coded 120 s.
- README: the journal is in `~\.nexus\journal\android`, and the end of a keep-awake period restores the screen
  timeout without turning the screen off (the phone sleeps after its own delay).

## [0.23.0] - 2026-10-31

### Added
- `act` reports the toasts shown during its gestures ("Copied", "Saved", "Network error"), in its text and in
  `structuredContent.toasts`. The phone helper reads them on the accessibility link it already keeps (nothing
  installed); codes are masked as in notifications and toasts of protected apps are left out.

### Fixed
- Typing no longer flashes a "Copied" toast (One UI) or the floating clipboard preview (Android 13+) twice per paste.
  The clipboard is now set by the phone helper with SystemUI's overlay suppression for the shell source, then pasted
  with `KEYCODE_PASTE`; the `clipboard` tool writes the same way. Checked on a Galaxy Fold (Android 17).
- `install.ps1` fingerprints the phone helper's sources too: a change limited to `phone/` was never reinstalled.
- Local build: `JAVA_HOME` is used only while it still holds a JDK. After a JDK update (winget moves the folder),
  apps started earlier keep the old value and the phone helper failed to compile; the installed JDK is found instead.

## [0.22.10] - 2026-10-31

### Fixed
- Antigravity's MCP client never initializes again after a 404 (its log: "session not found" until the app
  restarts), so after 27 minutes idle or a daemon upgrade its phone tools stayed broken. Its own expired or
  pre-restart session id (daemon format, `?agent=antigravity`) is now opened again. Claude and Codex keep the
  standard 404 and new initialize.

### Security
- CodeQL (GitHub default setup) and the OpenSSF Scorecard workflow run again on every push to main.

## [0.22.9] - 2026-10-31

### Fixed
- Antigravity's plugin guide is refreshed when its route points to the shared local daemon (the route itself is kept
  as it is); the installer used to answer "kept" and leave an older plugin in place.

### Changed
- Release: a push whose version is not released yet becomes the stable release right after its development build
  (same files); "Run workflow" still promotes by hand. CodeQL and OpenSSF Scorecard workflows removed.
- No binary in the repository: `nexus-query.dex` is built from `phone/NexusQuery.java` by every engine build
  (`phone/build.ps1`, pinned d8 checked by SHA-256) and embedded, byte for byte identical to the former committed file.
- Code quality, behavior unchanged (remaining CodeQL notes): boundaries (MCP host, HTTP connection, gesture step,
  video watch, timer) contain every failure except fatal ones (`OutOfMemoryException`,
  `InsufficientExecutionStackException`), which now end the process; listener stops catch `SocketException` only;
  resources disposed in `finally` blocks use `using`; long conditions split into named helpers (`Mutating`, schema
  `Bounds`, `LengthAllowed`); implicit loop filters written as `Where`; `Path.Join` for a plugin file copy.

## [0.22.8] - 2026-10-31

### Changed
- Code quality: CodeQL findings fixed at the root, behavior unchanged. Braces on single-statement bodies that shared a
  line with the next statement; disposable `TcpListener` and `StreamReader` released with `using`; integer products
  widened before conversion to `double`; a redundant cast, a constant condition and two unread assignments removed;
  implicit loop filters and projections written as `Where`/`Select`; `TryGetPropertyValue` instead of
  `ContainsKey` plus indexer; `readonly` fields; `Path.Join` where no later segment can be rooted; catch clauses
  narrowed to the real exception types, deliberate boundaries commented; GDI+ interop moved to source-generated
  `LibraryImport`.

## [0.22.7] - 2026-10-31

### Added
- Development channel: every push to `main` whose tests pass publishes a pre-release `vX.Y.Z-dev.N` with the same
  packages, checksums and build provenance as a release. Only NexusSystem's development channel installs it;
  `releases/latest` never points to one.
- `get.ps1` installs the release named by `NEXUS_RELEASE_TAG` (stable or development) instead of the latest one,
  still checked against that release's `SHA256SUMS.txt`.

### Changed
- The release workflow uses NexusSystem's shared `product-dev-release` and `product-promote` workflows; only the
  test and build steps stay here.
- A stable release is the promotion of a tested development build: the same files, checked against their
  checksums, published as `vX.Y.Z` at the same commit (Release workflow, "Run workflow"). Nothing is rebuilt.

## [0.22.6] - 2026-10-31

### Changed
- `plugin/` is now the single source of the NexusAndroid plugin for all three AI apps: Antigravity's manifest,
  logo and guide (shipped with the executable, as before), plus Claude Code's (`.claude-plugin`, `.mcp.json`) and
  Codex's (`.codex-plugin`, `.codex-mcp.json`) files. The NexusSystem catalog points to this folder at the release
  tag instead of keeping its own copies, so the guide can no longer drift between AI apps.

## [0.22.5] - 2026-10-30

### Fixed
- Windows PowerShell launched from PowerShell 7 inherits Core-only modules before its own, hiding `Get-FileHash`
  and `Unblock-File`. The installer now puts the current host's standard module directory first, preserving other
  module paths. A real Windows PowerShell regression starts with the conflicting order and verifies a known checksum.

## [0.22.4] - 2026-10-30

### Fixed
- Shared-token initialization uses a stable sibling lock file, like Relay and Browser. Concurrent installers reuse
  the same token, including when the file starts empty; consumers can still read the token during another install.
- Agreement tokens from another session (or already consumed) are always masked by their fixed format, including
  low-entropy values and the `accord=` prefix. The generic entropy scan and numeric code matching made the old
  behavior depend on the token's random bytes; deterministic regressions now cover both masking entry points.

## [0.22.3] - 2026-10-30

### Fixed
- Shared daemon token: every Nexus daemon installer now uses one token file (`NEXUS_MCP_TOKEN_FILE`, else
  `%USERPROFILE%\.nexus\mcp-token.txt`), reused when present and created once with an exclusive write; the user
  variable `NEXUS_MCP_TOKEN` is set to its content, and the daemon reads that file first. Installed after another
  Nexus product, the daemon answered 401 to the token of the variable (fresh-PC install, 30/10).
- The server announced version 0.21.0 in `initialize` and `/health` whatever its real version, so a native install
  looked like the old PyPI server; it now reports its own version.

## [0.22.2] - 2026-10-30

### Added
- Claude Desktop extension for Arm64 Windows: `nexus-android-arm64.mcpb` (native Arm64 build), next to
  `nexus-android.mcpb` (x64, also the MCP registry package), both in `SHA256SUMS.txt` and attested.

## [0.22.1] - 2026-10-30

### Changed
- Installation is file-only, never code run from memory: Microsoft Defender flags one-line installers that pipe a
  downloaded script into `Invoke-Expression` or `[scriptblock]::Create` ("Trojan:Win32/Commando.A!ml"). The main way
  is the NexusSystem app from the Microsoft Store; the manual way downloads `get.ps1` and `SHA256SUMS.txt` from the
  release, checks the hash (and optionally `gh attestation verify`), then runs `powershell -File .\get.ps1`.
  `get.ps1` no longer documents a piped form and always ends with its exit code.

## [0.22.0] - 2026-10-30

### Changed
- The native C# engine (.NET 10) is now the only engine: the Python package (`src/nexus_android`, `pyproject.toml`,
  `uv.lock`), its tests, its fuzzing harness and the Python Claude Desktop extension are removed. Installing needs
  neither Python nor uv, and the released executable needs no .NET either (self-contained).
- New public channel: each `vX.Y.Z` tag builds `NexusAndroid-win-x64.zip`, `NexusAndroid-win-arm64.zip` and
  `nexus-android.mcpb` (Claude Desktop extension, now the native binary), with `SHA256SUMS.txt` and a Sigstore build
  provenance attestation (`gh attestation verify <file> --repo pironjulien/NexusAndroid`), then publishes
  `server.json` (an `mcpb` package with its SHA-256) to the official MCP registry by GitHub OIDC.
- `get.ps1` installs the right zip for the PC's architecture from the latest release after checking its SHA-256,
  then runs `setup`. `install.ps1` (from a clone) builds with `dotnet publish` and runs the same `setup`.
- Tests: one xUnit v3 project (`tests/`, Microsoft.Testing.Platform, `global.json`) run by `dotnet test`: the
  former native contract programs, the native tests written in Python (typed responses, utilities, ADB selection
  reference, client registration) and the former `--selftest`. `test.ps1` and the CI run exactly that.
- The Antigravity plugin files moved to `plugin/`, the shared guard policy and the phone read helper to `native/`.

### Added
- `NexusAndroid.exe setup`, ported from the Python `setup`: finds `adb` or downloads Google's Platform Tools (size
  and SHA-1 checked), fetches the pinned scrcpy server (SHA-256 checked), declares the server to Claude Code, Claude
  Desktop, Codex and Antigravity (an earlier `uvx nexus-android` entry is replaced, a foreign one kept, files backed
  up), then waits for the phone; same options, exit codes and `NEXUS_PACK` result line.
- The server fetches missing Platform Tools and the scrcpy server in the background at start
  (`NEXUS_ANDROID_ADB_DOWNLOAD=0` turns this off) and uses a copy downloaded after it started.
- The shared HTTP daemon follows its restart request (`restart_request` of the supervisor spec): after an install it
  stops as soon as no call is in progress, and the supervisor starts the new binary.
- CI: gitleaks (whole history) and zizmor (workflow audit) on every push and pull request.

### Removed
- PyPI, MCP registry and Glama publishing through PyPI (`publish.yml`, `glama.json`): installation goes through
  NexusSystem or `get.ps1`. Earlier PyPI packages stay available.
- `--selftest` (now part of the test suite), the `mirror` command, the daily PyPI update check and its
  `~/.nexus/status/android.json` state, Linux support and the Linux/emulator CI jobs (the engine is Windows only).

### Fixed
- Native web contract: the DevTools test page closed its WebSocket right after answering, which reset the
  connection; on a slow runner Windows discarded the answer before the engine read it ("CDP exception hidden",
  CI of 30/10). The fixture now keeps the connection until the reader ends it, as Chrome does.
- `setup` refuses to edit an unreadable Codex `config.toml` (reported as failed, file untouched).

## [0.21.0] - 2026-10-30

### Fixed
- Common journal now in `%USERPROFILE%\.nexus\journal` instead of AppData: launched by Claude Desktop (an MSIX app), the engine's AppData writes went to a private copy the review and NexusSystem never saw.
- Native MCP server: tools without structured output (`map`, `functions`, `apps`…) no longer send
  `structuredContent: null`, which Claude Code rejected as a malformed result; the field is now omitted.
- Native `map` find: one readable line per hit again, as the Python version did (path, English title, section,
  `now:` current value, `open:` instruction), instead of raw JSON rows with escaped accents.

### Changed
- Agent guide documents the qualified split-screen protections, screenshot/video safeguards and recovery after
  an uncertain transport result. Replacing the shared server requires a fresh client initialization when its old
  connection persists; recovery never replays gestures, targets or accords and keeps PC-side investigation with
  the agent. The guide no longer presents one measured screen-read latency as a general guarantee.

### Added
- Native .NET 10 Android engine with the same 18 MCP input/output contracts as the reference server. It uses
  the existing Java phone reader, ADB, the pinned scrcpy control protocol and Windows OCR directly, without
  a Python production dependency. The reference engine remains available as an explicit installation choice.
- Controlled transport tests, independent Python/C# contract comparisons, image checks and a native-only
  interactive phone qualification driver. See `NATIVE-QUALIFICATION.md` for evidence and practical limits.
- Native production activation verified on 30 October: the shared executable on port 16180 exposes all 18 tools
  and answers a real Fold status read through a fresh authenticated HTTP MCP session. The already-open Codex
  chat's stale transport still requires an application reload; that client is not reported as revalidated.

### Fixed
- Shared native deployment uses the product's user-state directory outside MSIX AppData redirection, so the
  independent supervisor and the three AI applications load the same executable.
- Replaced incomplete native handlers with actual screen interaction, Unicode typing, settings, messages,
  drafts, notifications, files, captures, logs, contacts/calendar/location, AppFunctions, web reading and phone maps.
- Restored current references, scaled image coordinates, focus and coverage checks, precise effect reports,
  protected-app and password guards, emergency stop, user-presence checks and session-bound, single-use accords.
- Replaced the invalid custom WebP representation with standard PNG/JPEG output. Inline images are bounded
  to 2,000 pixels per edge, 2,560,000 decoded pixels and 500 KiB; EXIF orientation is applied before processing.
- Selected the active physical display on foldable phones and added lossless PNG to the shared phone helper,
  preventing Android's multi-display warning or an inactive screen from being treated as the screenshot.
- Video checks use the phone's actual global window state; stopping identifies the owned recorder by PID and
  its exact private file argument, preserving its fifteen-second MP4 finalization window instead of killing a shell.
- ADB selection preserves the remembered hardware identity across USB/Wi-Fi and daemon restarts; an invalid boot
  observation neither performs another transport query nor alters remembered state.
- Split-screen safeguards judge the packages of both touched elements as well as the focused app. Protected
  irreversible actions and unnamed buttons are refused; a visible bank requires screenshot confirmation, and
  any session observing it during a recording permanently discards that recording and stops its private producer.
- File transfers pass exact argument arrays to ADB, preserving Android directory names containing quotation
  marks, spaces and Unicode without command-line reinterpretation.
- Native phone status uses one fresh ADB batch, including hardware/boot identity, instead of repeating device
  discovery and building an unused UI tree. Verified identity is shared only within the current operation's phone
  lease; failures invalidate the transport and background restoration still checks the actual device. Paired HTTP
  measurements reduced status from 1.14 s to 0.20–0.24 s on the Fold, versus 0.20–0.21 s for the reference engine.
- Restored masked text and image replies, recurring calendar instances, message pagination, protected crash
  filtering, intent checks, APK resource/DEX routing and masked device-state comparisons.
- Added authenticated JSON HTTP sessions, cancellation, ping, honest protocol negotiation, session deletion
  and resource cleanup; unsupported SSE GET requests return 405.
- Native builds, test outputs and runtime versions stay outside OneDrive. Installation preserves the selected
  runtime and never interrupts an active shared daemon by itself.

## [0.20.3] - 2026-10-28

### Changed
- Public agent guide: progress updates use ordinary commentary; question tools are reserved for actual questions
  that require a user answer. The guide remains shared by the product's clients, without private profile rules.
- Antigravity plugin manifest: `displayName` « NexusAndroid », so Antigravity shows the product name instead of the technical id.

## [0.20.2] - 2026-10-27

### Changed
- CodeQL findings addressed: reasons written in silent `except` blocks, a regex character class without duplicates,
  unused imports and variables removed; the others dismissed on GitHub with their reason.
- Shared guard policy (`garde_fous.py`): lowercase Cyrillic and Greek look-alikes (в к м н т β η) are detected again.

## [0.20.1] - 2026-10-27

### Added
- CodeQL code scanning of the server (Python), the phone-side helper (Java) and the workflows, on every push and
  weekly.
- Coverage-guided fuzzing (Atheris, `fuzz/`, `.github/workflows/fuzz.yml`) of the shared masking (cards, IBANs,
  announced codes, tokens, e-mails never come out of any text) and of accords (valid for the exact action only, once).
- The Claude Desktop extension attached to a release is signed (build provenance, Sigstore bundle
  `nexus-android.sigstore.json`).

### Changed
- `SECURITY.md`: disclosure timeline (first answer within 3 days, fix and advisory usually within 30 days); the
  committed `nexus-query.dex` explained (source, pinned build).
- Shared guard policy (`garde_fous.py`) brought up to date: zero-width and other format characters, and common
  Cyrillic or Greek look-alikes, no longer hide a word that needs confirmation.

### Fixed
- Log lines that start like a stack frame (`at …(`, `#00 pc …`) no longer escape masking: tokens, e-mails, cards
  and IBANs are masked there too, line numbers and addresses kept (found by the new fuzzing).

## [0.20.0] - 2026-10-27

### Added
- The server sends its icon and website to clients when they connect (`serverInfo`, the same as in `server.json`),
  and announces how long its tool list stays fresh (one minute, private cache: MCP protocol 2026-07-28).

### Changed
- `web` and `launch` are marked as reaching the outside world (`openWorldHint`): `web` reads Internet pages, `launch`
  opens `https:`, `tel:` and `mailto:` links. Clients can ask for confirmation accordingly.

### Fixed
- `look` and `act` no longer crash on a screen holding an element one pixel high or with inverted bounds
  (`ValueError: y1 must be greater than or equal to y0` while drawing the [N] marks; seen 4 times in the daemon log on
  10/26): the outline is clamped to the element.
- Daemon log: a client that leaves without closing its connection no longer writes a `ConnectionResetError`
  traceback (`_ProactorBasePipeTransport._call_connection_lost`, a known asyncio quirk on Windows, harmless): 606 of
  them drowned the real errors on 10/27. Every other asyncio error is still written.

## [0.19.0] - 2026-10-27

### Changed
- The phone captures the screen without loss (WebP lossless from Android 11, PNG before) instead of JPEG quality 90:
  the image sent to the AI is no longer compressed twice, so small text keeps no JPEG artifacts. Measured on a Galaxy
  Z Fold over Wi-Fi ADB (Settings screen, 1248×1972): 109 ms instead of 163–185 ms per read, 467 KB instead of 160 KB
  over the link. The phone-side helper takes `--format jpeg|lossless` (JPEG stays the default).

## [0.18.0] - 2026-10-27

### Changed
- Screen images sent to the AI (`look`, `act`) follow the common Nexus image rule of 27/10: long side up to
  2000 px and 2.56 MP (was 1568 px and 1.15 MP; a 1080×2340 screen is now sent as 923×2000 instead of 724×1568),
  lossless WebP while it fits 500 KB (was 200 KB, so a real screen went lossy), then quality 90, 80, 70…; never over
  500 KB. Small text is read better (98.8 % of characters instead of 92 % in our benchmark).

### Added
- `server.json`: `icons` (Nexus family medallion, PNG and SVG) so the MCP Registry and its clients show the
  product icon.

## [0.17.0] - 2026-10-27

### Added

- Second tested device: an Android 14 emulator (Google APIs, x86_64). A new CI job `emulator` (public repository,
  Linux with KVM, `reactivecircus/android-emulator-runner` pinned by SHA) runs `tests/test_emulator.py` on every push:
  the real server over stdio and the real `adb` call `phone`, `look` (elements and image), `launch`, `act` (keys,
  scrolls, typing read back), `settings` (six reads, then a volume change restored), `apps`, `files`,
  `notifications`, `checkup`, `logs` and `clipboard`. The tests are marked `emulator` and skipped unless
  `NEXUS_ANDROID_SERIAL` names an emulator, so they never touch a real phone.
- README: the NexusAndroid medallion (Nexus family icon) above the title.

### Fixed

- `files(action="list", path="/sdcard")` described the `/sdcard` link (`/sdcard -> /storage/self/primary`) instead of
  listing the shared storage: the folder is now listed with a trailing slash, so the link is followed; a file path
  gets a clear "Not a directory" error. Found by the emulator tests.

### Changed

- README compatibility: one consistent statement for other systems. Linux: the server is tested against the emulator
  in CI, no real phone yet, no installer; macOS: not tested; the installer, `test.ps1` and OCR are Windows only.
- Publishing: `pypa/gh-action-pypi-publish` pinned to v1.14.3 (`7245906`, fixes GHSA-5xjx-3w67-w9x9).

## [0.16.2] - 2026-10-27

### Added

- Antigravity plugin logo: the Nexus family icon (`plugin/logo.png`, 256 px, `logo` key of `plugin.json`), copied
  with the plugin by `setup`, like the other Nexus products. The `.mcpb` bundle icon (512 px) is exported from the
  medallion at its full source resolution.

## [0.16.1] - 2026-10-26

### Changed

- Nexus family icon for the `.mcpb` bundle (`mcpb/icon.png`, 512 px): the NexusAndroid phone pictogram set in the
  julienpiron.fr medallion (clean silver ring, inner circuits faded), the same on the site and in every Nexus product.

## [0.16.0] - 2026-10-26

### Added

- `phone` reports `code_required`: a lock screen that Android keeps unlocked (trusted place or device, Smart Lock:
  `dumpsys trust` says `deviceLocked=0`) reads `locked: true, code_required: false`, and its text says it is lifted by
  `look` or the first gesture. Read in the same single round trip; an unreadable trust state counts as a code.

### Changed

- Server instructions and agent guide: a lock screen with no code needed is lifted by `look` or `act`, the agent no
  longer asks the user to unlock the phone; only a phone that requires its code is left to the user (still no code
  ever typed). The `look` header and the refusal of a gesture now say the code is required.
- Real-phone scenarios (`test.ps1 -Full`) lift a lock screen without code like the server instead of stopping, and
  compare automatic brightness on its mode (Android recomputes the value itself).

## [0.15.0] - 2026-10-26

### Added

- `nexus-android mirror`: the phone's screen on the PC through scrcpy (installed by the user, e.g.
  `winget install Genymobile.scrcpy`), started with the same `adb` as the server so the agents' link stays up;
  options pass through to scrcpy, `NEXUS_ANDROID_SCRCPY` gives its path. No app installed on the phone.

### Changed

- README, Updates: a declaration written by `setup` 0.11 to 0.12.1 still names a version; running `setup` once
  switches it to the unpinned one.

## [0.14.2] - 2026-10-26

### Fixed

- `~/.nexus/status/android.json` no longer stays on `checking` when the server is stopped during its update check (a
  client that starts it only to list the tools): the state is written once, with the result.

## [0.14.1] - 2026-10-26

### Fixed

- `setup` reads the AI app scope from `NEXUS_PACK_TARGETS`, the variable the Nexus pack sets (1.6.7 and later); set
  but empty, no AI app is touched. `NEXUS_PACK_APPS` (0.14.0) is still read when it is absent.

## [0.14.0] - 2026-10-26

### Added

- `setup --apps claude-code,codex` (or `NEXUS_PACK_APPS`, passed by the Nexus pack from `-Only`/`-Skip`): only these AI
  apps are declared, the others are not touched; an unknown name is refused.
- CI: Python 3.15 in the public test matrix.

### Changed

- `setup` tells the phone and the AI apps apart: `Phone connected` and `AI apps NOT configured: ...` are separate
  lines, `Ready.` only when both are fine, and the exit code says which failed (0 ready, 1 `adb` or phone, 2 an AI
  app, 3 both). Before, a failed declaration still ended with "Phone ready" and 0 once the phone answered.
- The declared command and every README command no longer force `--python 3.14`: uv takes an installed Python 3.12
  or newer, or fetches one (`uvx nexus-android`). The VS Code and Cursor buttons follow.

## [0.13.1] - 2026-10-26

### Added

- `NEXUS_ANDROID_MANAGED`: set by a plugin that pins the server version (the nexus-plugins catalog); the server then
  prepares nothing and its state says the update comes with that plugin.

## [0.13.0] - 2026-10-26

### Added

- The server keeps itself up to date, outside any app container: at start, in the background and at most once a day,
  it asks PyPI for the latest version and, when started by `uvx`, prepares it in uv's cache for the next start of the
  AI app; its own copy of the Platform Tools is updated from Google's SDK repository (in a folder per version, the
  older one removed once unlocked). `NEXUS_ANDROID_UPDATE=0` turns this off.
- `~/.nexus/status/android.json`: version, latest version, state (`idle`, `checking`, `updating`, `done`, `failed`),
  time of the check and a short message, written at every start for the Nexus app.

### Changed

- `setup` declares `uvx --python 3.14 nexus-android` without a version: the cached version still starts offline, and
  the next one arrives through the server's own update. Earlier pinned entries of ours are replaced at the next
  `setup`.
- README, Quick start: uv is installed with `winget install --id astral-sh.uv -e` instead of piping a downloaded
  script into PowerShell (`irm … | iex`), a command line antivirus engines flag.

## [0.12.1] - 2026-10-25

### Fixed

- `setup` now declares the server to the current Store version of Claude Desktop, which reads
  `%LOCALAPPDATA%\Claude-Data\<package>\claude_desktop_config.json`; a folder Claude has left (marker
  `.user-data-left.*`) is skipped, and the Store package is found whatever its prefix (`AnthropicPBC.Claude_…`).

## [0.12.0] - 2026-10-25

### Added

- Claude Desktop extension: `nexus-android.mcpb` (MCPB, server type `uv`) attached to every release, the host
  installing the same version from PyPI. Download link and *Install* buttons for VS Code and Cursor at the top of
  the README.
- Compatibility list: what has been tested (Galaxy Fold `SM-F971B`, Windows 11) and what is only expected, with a
  device report form for issues.

## [0.11.0] - 2026-10-25

### Added

- `setup` declares the server to the AI apps found on the PC: Claude Code (`claude mcp add --scope user`, nothing
  when a nexus-android plugin is enabled), Claude Desktop (classic and Store installs), Codex
  (`[mcp_servers.nexus-android]`, nothing when a nexus-android plugin is enabled) and Antigravity (a
  `nexus-android` plugin with the server and the agent guide, never a global entry; an older global entry of ours is
  removed). Each runs `uvx --python 3.14 nexus-android==<version>`; entries written otherwise by the user are kept,
  every edited file is backed up in `~/.nexus/nexus-android/backups` first.
- Nexus pack mode: `NEXUS_PACK=1` (or `setup --no-wait`) gets `adb` and declares the server without any question or
  waiting for the phone; exit code 0 on success, last line `NEXUS_PACK_RESULT Client=state; ...`.
  `--no-register` leaves the AI apps alone.
- The Antigravity plugin and the agent guide ship inside the package (`nexus_android/plugin`).

## [0.10.0] - 2026-10-25

### Added

- `adb` is downloaded when the PC has none: the server takes the current stable Platform Tools for this system from
  Google's SDK repository (the manifest `sdkmanager` reads), checks the size and SHA-1 Google publishes and unpacks
  them in `~/.nexus/nexus-android/tools/platform-tools`. An installed `adb` comes first (`NEXUS_ANDROID_ADB`, `PATH`,
  winget, Android SDK); `NEXUS_ANDROID_ADB_DOWNLOAD=0` turns the download off.
- `nexus-android setup`: first connection guided in a terminal. It gets `adb`, shows the USB debugging steps, waits
  for the phone (authorization prompt included) and registers it for this PC.
- `nexus-android --version`.

### Changed

- No phone set up yet: the error now lists the steps for the agent to relay (Build number, USB debugging, data
  cable and File transfer, the authorization prompt) with Android's official guide and the makers' USB drivers.
  Unauthorized phone: what to do when the prompt does not show. Linux "no permissions": the udev rules to add.
- README: Quick start rewritten for beginners (uv, `setup`, one command per client, Antigravity's raw config);
  every `uvx` command runs the tested Python 3.14.

## [0.9.12] - 2026-10-25

### Added

- `NEXUS_JOURNAL=0` (also `off`, `false`, `no`) in the server's environment turns the shared journal off: nothing
  written, no folder created.

### Changed

- CI: the private development copy tests Python 3.14 only and skips Scorecard; the public repository keeps the full
  3.12–3.14 matrix. A newer push cancels the running test (Windows minutes count double on private repositories).
  The computed Python version reaches the scripts through the environment, never expanded inside them.
- Workspace reorganisation: the shared guardrail policy, the shared image rule and the comparison benchmark moved to
  their new locations; paths and links updated accordingly.
- Skill: `look` is described as text first (element list alone; the image is joined only when needed or asked for).
- The MCP session to AI mapping used by the journal keeps the 32 most recent sessions, like the per-session screen
  views (it grew without limit on the shared daemon).
- Real-phone smoke run, `pytest` marker and the `map note` error message in English.
- Benchmark: the test environment path is computed like `test.ps1` does instead of a fixed key.

### Fixed

- `install.ps1` no longer fails on a new machine when it runs the offline tests: it first prepares the development
  dependencies in the uv cache (online), and skips the tests with a warning when Node.js is missing.
- Real-phone smoke run counts unread conversations with the `UNREAD` marker the server actually writes.
- README, Privacy: the journal written since 0.9.8 under `%LOCALAPPDATA%\NexusJournal\android\` is documented (what
  it holds, how to delete it or turn it off); it used to say no log was written.
- Text first: server instructions, `act`, `draft`, `launch`, skill and README no longer promise the image after an
  unverified step (`~`). Since 0.9.10 it is joined only when the screen did not change; otherwise
  `look(show="both")`. Server instructions and `act` stay under 2048 characters.
- Tests: the wait for the user to let go of the phone is checked every 0.25 s, and MMS photos are read in one batch
  then one by one when missing (EXIF orientation applied, unreadable ones flagged); the journal tests no longer leak
  session state.

## [0.9.11] - 2026-10-24

### Fixed

- Changelog of 0.9.9: the text-first benchmark is 12 out of 12 in each mode (24 trials in total), and the token
  saving is measured in uncached tokens for Codex (13,050 instead of 32,314), as in the shared benchmark record.

## [0.9.10] - 2026-10-24

### Changed

- `key home` and `key back` are read back from Android's own state (`dumpsys`), never from screen text or the UI
  tree: home is `✓` when the launcher is in the foreground; back is `✓` when another app or another activity of the
  app comes to the front, both known before and after (a ticking counter, a clock or a tree that becomes readable is
  no proof). Otherwise `~` says what was seen: same app and activity (nothing to go back to, ignored, or a page
  inside the activity, not compared). Nothing is read through accessibility, so protected apps stay untouched.
- Text first after a gesture that cannot be read back (`~`, such as a tap): the image is joined when the final screen
  is the one read during that step, before its gesture (nothing changed), or when that step read nothing; a changed
  screen shows the effect in the list. A failed step (`✗`) or a lost link (`?`) still joins the image.

## [0.9.9] - 2026-10-24

### Changed

- Text first by default (shared Nexus image rule, section 2): `look`, `act` and `launch` return the element list
  alone; the image is joined when a step is not read back (`~`, `✗`, `?`), when the screen has no readable element
  (canvas, game, video), for a `region` zoom, or on request (`show`/`then` = `both` or `image`). Measured on a real
  Galaxy Z Fold before switching: 4 read-only tasks, each with and without the image, by Claude, Codex and
  Antigravity: 12 out of 12 in each mode (24 trials), with fewer tool calls (Claude: 13 instead of 18) and fewer
  uncached tokens for Codex (13,050 instead of 32,314).

## [0.9.8] - 2026-10-24

### Added

- Shared Nexus tool journal (same format as Nexus Windows, Browser and Relay): one line per gesture of a batch and per
  tool call in `%LOCALAPPDATA%\NexusJournal\android\<agent>\<YYYY-MM>.jsonl`, read by the monthly review. The calling
  AI is recognised from its MCP client name (then the session it opened, then its User-Agent); an unknown client of
  the shared daemon is logged for nobody. `app` is the package name only; the error is a fixed cause from a closed
  list, never a piece of the message (even its start can carry a contact name, a number or a path); no screen text,
  SMS, typed text or code. Lines go through a bounded queue written by a separate thread: a slow disk never holds a
  gesture or the phone lock; a full queue drops the line. A batch refused before its first step gets one `act` line.

## [0.9.7] - 2026-10-24

### Changed

- Images sent to the agent follow the shared Nexus image rule: longest side at most 1568 px and at most 1.15
  megapixels (never upscaled), WebP lossless when it fits in 200 KB, otherwise quality 85 then 70, never above 500 KB
  (Antigravity rejects larger requests). On the Fold: Settings 45 KB, home screen 67 KB (JPEG before: about 72 and
  105 KB), 853×1348 instead of 810×1280. MMS photos too, turned upright from their EXIF orientation.
- A look whose image is the same as the last one this client received (same area, same [N] marks, same screen size,
  same content including the system bar and text read by OCR, and a 64×64 colour fingerprint within noise) does not
  send it again and says "image unchanged"; coordinates keep the scale of the image the agent has. A client of the shared
  daemon without its own session always gets the image (another agent may have received the last one).

## [0.9.6] - 2026-10-24

### Changed

- Faster on the phone without dropping any safeguard: the screen is read once it has been still for 500 ms
  (UiAutomator's own idle wait) instead of 1 s; the wait while the user touches the phone ends as soon as they let go
  (checked every 0.25 s instead of every second); no pause after the last step of a batch (the pause before
  re-reading the screen stays); accented text is pasted through the scrcpy server already open for gestures instead
  of starting one for each paste (about 2 s saved, the user's clipboard is still given back). Measured on the Fold
  (8 rounds): opening Settings 5.7 s to 1.8 s, reading the screen 1.2 s to 0.7 s, a full Settings walk-through
  19.6 s to 13.8 s. Typing keeps its checks: the field is read before and after.
- `launch` takes `then` like `act` (`both` by default: image and elements; `elements` or `none` when the agent does
  not need the image).

### Fixed

- A named target half hidden behind another clickable drawn in front of it (Settings' floating search bar over the
  last row) is touched where it shows, not at its center, which hit the bar; with no free part, it is refused ("scroll it
  into view first"). A label drawn on its own button is still touched there.

## [0.9.5] - 2026-10-24

### Security

- Screen recording: the foreground watch now starts the moment `screenrecord` is launched, before its pid is read
  and its start check (up to about 11 s). A banking, payment or identity app shown briefly while the recording was
  starting was filmed without being seen, and that time was counted as watched; it now discards the video (start
  refused, file erased from the phone), and unwatched time is counted from the launch. A recording whose pid is not
  read yet is stopped by finding its own `screenrecord` process (never `pkill -f`, which also matches the shell
  citing the file). When the encoder refuses the 720p size, the retry gets its own file and its own unwatched time,
  and the failed try's pending reading is settled first: a late bank reading refuses the start instead of erasing
  the retry's file. Codex reviews of 0.9.4 and 0.9.5.

## [0.9.4] - 2026-10-23

### Fixed

- `test.ps1` now forces uv offline and forbids automatic Python downloads. Missing interpreters or cached locked
  dependencies fail with preparation instructions. Pyright uses its bundled JavaScript and an already installed
  Node.js, avoiding its Python wrapper's update checks and automatic Node installation. CI prepares the cache
  separately before the offline check; the Python matrix and real-phone option are preserved.

- Screen recording: the end of `screenrecord` is now watched every 50 ms (a free local check) instead of only at the
  next foreground reading (every second). A banking app read by a tool just after a recording ended on its own no
  longer discards the sound video; the remaining uncertainty, under 50 ms, still discards it to be safe (Codex
  review, round 4). The end is watched in its own thread, so a slow foreground reading (up to 5 s of ADB) no longer
  delays it, and a reading that started during the recording but returns after its end no longer counts the wait
  after the end as unwatched time (a sound video was discarded) (Codex review of 0.9.4).

### Changed

- Development dependencies: pyright 1.1.407 to 1.1.414; build backend accepts uv_build up to 0.13.x.
- Pillow 12.3 to 13.0 (minimum raised to 13.0.0); ruff 0.17.0 to 0.17.2. Checked under Python 3.12 and 3.14 and on
  the real phone (screenshot, reading, prepared reply with accents, no sending).

## [0.9.3] - 2026-10-20

### Fixed

- Windows installer of the maintainer's own setup no longer creates the shared daemon token when it is missing (it stops and points to the sync script, the only place the token is created).

- Screen recording: readings and recording start and end times are dated with a fine clock (`time.perf_counter`).
  Under Python 3.12 on Windows, `time.monotonic` only ticks every ~16 ms, so a banking app read just after a video
  ended got the same date as that end and wrongly discarded a sound video (CI failure under Python 3.12 only).

## [0.9.2] - 2026-10-20

### Security

- Threat model written down (README, Safeguards): the agent must never be able to make an outward action (send,
  call, pay, publish, transfer) leave that differs from the one the user approved. The contract sits at the boundary
  of each physical injection: every tap (each tap of a double tap), every swipe of a scroll and every submit key is
  sent right after its own fresh reading of the screen, judged on it and compared with the approved identity. A
  change faster than the gap between that reading and the ADB injection is stated as out of reach.
- One canonical identity of the approved action, the same however the target is aimed (tree, coordinates, OCR):
  foreground app, what the tree elements say in document order (texts, or a keyed seal of the raw text when masked:
  HMAC with a per-process secret, never shown), and the complete target of the gesture (resource id, bounds and
  drawing order of the element that receives the tap, the tap point, start and end of a swipe or drag, direction and
  count of a scroll, the field that has the focus for a key). A token for one IBAN or card no longer sends another
  that masks the same way, two fields that swap their values or another foreground app with the same texts are
  refused, a token for one of two Send buttons no longer taps the other, a swipe token no longer works with another
  end point, a token for Enter no longer works once the focus moved, and two stacked buttons whose drawing order
  changed are not the same action. Texts are bound raw (leading and trailing spaces included), selected states like
  checked ones. The token is bound to that identity only; the readable summary (recipients,
  content, attachments) is shown with it but is not compared, so a 2-pixel shift that moves a text from the header
  to the body does not void it.
- A submit key (Enter and equivalents) must be alone in its step (`enter enter`, `tab enter` are refused). After a
  key that can move the focus (tab, arrows), the focused field and the app are read again before the next one:
  `tab delete` no longer clears the next field when it is a password.
- `type` only types into an editable field that has the focus, even with `confirm=true` (a focused Send button would
  be clicked by a typed space), and every control character (line break, tab) is pasted as text, never sent as the
  Enter or Tab key; the same holds for routines and their parameters.
- A scroll is judged where the finger really lands (its start, a third of the screen away from the aimed point), on
  what the finger actuates there (a button or a slider, not a text bubble it crosses); its end is judged too when the
  start is on a slider. A scroll without `confirm` no longer starts on a "slide up to send" slider; in a banking,
  payment or identity app, a scroll whose start is on a "slide to pay" slider is refused even with `confirm=true`.
  With an accord, one scroll per step. Only up, down, left and right are scroll directions (in and out made a
  motionless swipe, a disguised tap).
- The second tap of a double tap is judged again after the first, on a quick reading of the screen that does not
  wait for it to settle (`--quiet 0` in the phone reader, about 120 ms measured on the Fold); if that reading fails,
  has no tree or takes more than 250 ms, the second tap is not sent and the agent is told that the first one was.
  Without the phone's quick reader, a double tap is refused before any tap. No double tap on a send, call or pay
  button.
- What the UI tree does not describe is never bound to an accord: a target found only by OCR, a drawn surface of any
  size over the target or the recipient, a drawn surface without tree text in the header, or a tree without text.
  Such an outward action is refused, the user does it.
- OCR codes are blacked out on `look` images and in saved screenshots, before encoding. A saved screenshot reads
  every large drawn surface (labelled or not) seen by either of its two tree readings, judges the OCR need on each
  reading, and is refused without `unmasked=true` when the OCR is unavailable or fails.
- A screenshot is refused before anything is written when a banking, payment or identity app is seen by any reading
  (foreground read again after the image even when the first tree failed; an app whose elements cover at least a
  quarter of the screen), and `unmasked=true` never allows it.
- Screen recording: a reading naming a protected app taints the video for good, even when it is partial; any
  reading of the screen state by any tool (a screenshot that sees a bank included) feeds the video guard right away;
  a reading started while recording counts even if it ends after screenrecord stopped (the evidence is dated by the
  start of its reading), while one started before the recording or after its noted end never taints a sound video.
  A banking app seen while measuring the display, after the first check, stops a recording from starting. A reading counts as watched only when it names the
  foreground app, or the screen is off (`Asleep`, or Always On Display: Dozing with every display in DOZE or OFF);
  Dreaming does not.
- Masking: card numbers and IBANs are found by a candidate scan on the original text; every start is tried, the
  union of all valid windows is masked (an IBAN next to a card, or two in a row, leave nothing out). An IBAN must
  have the exact length of its country (SWIFT IBAN registry) and a valid mod-97 key; groups may be separated by one
  or two spaces, no-break spaces, dashes, dots or a line break (CRLF included), in any case, even glued to a word
  ("…189EUR"). Cards
  followed by an expiry date or a CVV, after a decimal number, before a full stop, with a letter glued in front, or
  grouped with double spaces, dots or a line break are masked.

### Changed

- Multi-line text is pasted through the clipboard: a line break is text, never the Enter key (which can send).
- A swipe or drag is judged on one reading for both ends (a session timer ticking between two readings no longer
  refuses it); positions of the elements other than the target are left out of the identity (a 4-pixel shift or the
  keyboard opening no longer void an accord). A text that changes on screen ("typing…", a timer) still voids it, on
  purpose: the approved screen is no longer the one shown.
- A video or photo preview beside a send button and a recipient that the tree describes no longer blocks the accord.
- `look` without OCR (outside Windows, or engine failure) returns the image with a clear warning that drawn codes are
  not masked, and only runs the OCR for a large drawn surface without tree text (latency).
- Card masking only accepts real card groupings (4-4-4-4 followed or not by 1 to 3 digits, 4-6-5, 4-6-4, 4-4-5,
  4-3-3-3, or one block of 15 to 19 digits) and card first digits (2 to 6): calendars, lottery draws, number tables,
  SIRET (14 digits) and EAN-13 barcodes are no longer masked; an IBAN-like start in ordinary text ("Vol AF12 …") is
  no longer masked either.
- Screenshots no longer refuse the home screen because of the small Samsung Wallet handle.
- `launch`: the accord shows the resolved package, not the fragment typed by the agent.

### Fixed

- Screen recording: a video that ended by itself before the watch saw it gets its end time at the first collection,
  so a collection retried after a failed pull no longer erases a sound video.

## [0.9.1] - 2026-10-20

### Security

- Banking, payment and identity apps: when the UI tree cannot be read, a gesture aimed by coordinates is refused even
  with `confirm=true` (the protected app is now taken from the foreground state, not only from a readable tree).
- Keys: in a protected app only navigation and safe keys go through; Enter, D-pad center and any other validation
  key are refused even with `confirm=true` and an accord, and so is a typed line break. With a password field
  focused, no key but navigation (back, tab, arrows). Keys other than navigation need a readable tree. The accord of
  a key now covers the whole key sequence: a token for `enter` is refused for `tab enter` or `delete enter`.
- A swipe that starts on an outward label ("Glisser pour envoyer", "Slide to pay") needs the accord like a tap, not
  `confirm=true` alone; one accord per swipe or drag.
- The action bound to an accord now covers every phone number and e-mail address shown on screen (the dialer number
  anywhere, not only in the top 18 %), named attachments and the rest of the app's text (body, preview). A token for
  number A no longer calls number B. When the UI tree cannot be read, no token is given and the outward gesture is
  refused.
- Screen recording: the foreground app is checked about every second while recording; a banking, payment or
  identity app seen even once marks the video for good, which is erased from the phone without being pulled. A gap
  of more than 5 s in that check discards the video too. `stop`, the collection of a finished video by the next
  `start`, and the server shutdown all go through the same check; `start` checks the foreground before collecting
  the previous video.
- OCR: security codes found on the image (UI tree without text, or a large drawn surface such as a SurfaceView or
  TextureView without text) are blacked out on the image `look` returns and in saved screenshots, before encoding.
- Masking: bank card numbers (Luhn) and IBANs (mod 97) are masked by the same function as security codes, so in every
  text output (screen, notifications, SMS, clipboard, calendar title and place, logs, web, map).
- `web`: the banking, payment, tax and identity site rule is checked again on the address returned with the page
  text; a page that moved to such a site, or that does not give its address, returns nothing.
- No typing when the active field cannot be read, even with `confirm=true` (it could be a password field).

### Fixed

- A finished video whose collection fails no longer loses its handle: `start` stops, nothing new is recorded, and
  `stop` tries again.
- After a failure, the scrcpy gesture channel waits 60 s before trying again (`input` meanwhile), or retries at once
  after a reconnection, instead of paying the start-up delay on every gesture.
- Screen size and fold posture are read again on every screen reading, image or not (rotation, folding).
- Waiting for an app to come to the foreground is a real 5 s deadline, slow reads included.
- `act` says when the phone does not report its last touch (no `lastUserActivityTime`): the "user is using the phone"
  check is then inactive.
- Settings map: the phone's language falls back to `ro.product.locale` when `persist.sys.locale` is empty.
- Xiaomi, Redmi, POCO: a gesture refused by Android (`INJECT_EVENTS`) now says to turn on "USB debugging (Security
  settings)" and is not counted as sent.
- Clipboard: a phone that stops answering in the middle of a reply gives a clear error instead of a raw socket
  timeout.
- `look` reads the routines file once instead of once per routine.

## [0.9.0] - 2026-10-20

### Added

- `map` tool: the agents know the whole phone instead of searching on screen. `find` answers "where is X set" from
  the user's words with the path from Settings, the current value and a direct way in (`launch(action=…)` with the
  row highlighted, or `map(action="open", target=…)`; for a sub-screen without its own entry, the nearest screen to
  open and what to tap). The phone's search index is reserved for system apps (`READ_SEARCH_INDEXABLES`, refused to
  ADB), so the map is rebuilt offline from the phone's own Settings APK (pulled compressed, about 10 s over Wi-Fi):
  every screen (`res/xml`, about 420 on One UI 8) and row, titles in the phone's language, the fragment each screen
  belongs to (read from the app's code) and the exported activity that opens it. It is cached on the PC and rebuilt
  by itself when the Settings app or the system build changes. Screens drawn by code (Galaxy Buds, Galaxy Wearable)
  are added with `note`, which records the screen being shown under the path the agent gives (switch states
  included). `snapshot` and `diff` save and compare the phone state: settings values (`system`, `secure`, `global`),
  apps and versions, sensitive permissions granted, default apps, device admins, paired Bluetooth devices; secrets,
  identifiers, addresses and numbers are masked before anything is written, with a short fingerprint so a change is
  still seen. Pure Python readers for resource tables, binary XML and dex files (`apkres`), no Android tool needed:
  sizes and offsets checked, dex decoded at instruction boundaries, a truncated or forged file is refused
  (`FormatError`), never a crash. English titles are indexed too ("Extend Unlock" finds "Prolonger le
  déverrouillage"). `open` only opens a screen the map gives (with the row highlighted); `note` refuses banking,
  payment, identity and password manager apps, checked on the screen read, the foreground activity and every
  element, never records a password field, and refuses when the foreground changed during the read.

- Gestures go through scrcpy's control channel instead of one `adb shell input` per gesture: a tap leaves in under
  1 ms instead of about 150 ms (measured on the Fold), the channel opens once (about 1 s) and closes after 60 s
  without a gesture; `input` remains the fallback. Two new gestures need several fingers: `zoom` (in or out around a
  target, strength 1 to 3; the fingers stay out of the status bar, the edges and the search bars, a pinch is
  horizontal when there is room) and `drag` (held, moved, dropped: icons, files, list items; guarded at both ends,
  `input draganddrop` as fallback).

- Going in circles is reported: the same gestures on the same screen 3 times with nothing changed, or 3 batches in a
  row that leave the screen unchanged, add a warning at the top of the response with what to do instead (map,
  look, another target, ask the user). Screens are compared by a short fingerprint of their elements, without the
  status bar clock and the keyboard focus; each agent session keeps its own count.

- Routines shared by the three agents (`~/.nexus/nexus-android/routines.json`): `act(remember="name")` saves a
  batch that went through every step, with stable targets (resource id, then visible text, then accessibility
  description; never `[N]` or coordinates, a coordinate tap is saved by the element it hit); `act(routine="name",
  params={...})` replays it; a typed text made only of `{{x}}` is a parameter, and while recording `params` gives the
  values actually typed. Guardrails apply on replay (confirm and accord are never saved); `look` lists the routines
  of the app in the foreground. New stable targets for any gesture: `id:<resource id>` and `desc:<description>`.

- `apps` tool: `info` (version, dates, source), `stop` (force-stop, free), `clear` (all the app's data),
  `uninstall` (a system app is only hidden for the user, `restore` brings it back), `install` (an .apk from the PC,
  sensitive folders refused, update keeping the data). `clear`, `uninstall` and `install` need `confirm=true`; the
  system's own parts (phone, interface, Settings, store, keyboard, Google services) are never cleared or
  uninstalled, nor banking, payment and identity apps (the user does it).

- `web` tool: web pages on the phone read through Chrome's DevTools protocol (`adb forward` to
  `chrome_devtools_remote`, or an app's `webview_devtools_remote_<pid>` when its WebView allows debugging), without
  scrolling or touching the screen: whole text of the page (also outside the screen), title, address, links;
  default = the page of the app in the foreground; `query` keeps the matching lines; `tabs` lists the pages. Read
  only (`innerText` and links, never a field value); codes masked line by line, tokens, e-mails and numbers masked;
  banking, payment and identity apps never read. Minimal WebSocket client in the standard library (no dependency).
  Chrome answers only in the foreground (Android freezes it in the background).

- Visual fallback when the UI tree has no text (games, Flutter or hand-drawn apps, map labels): the text seen on
  the image is read by Windows' own OCR engine (`Windows.Media.Ocr`, the user's installed languages; local, no
  online service, no dependency; about 0.5 s), listed by `look`, and a gesture aimed at a visible text missing from
  the tree finds it on the image, tolerating OCR noise (at least 75 % alike: « Champ-de-Mars » read « *dhamp7de-Mars »
  on the satellite view of Maps, tapped). OCR text goes through the same guardrails (sending or paying words, protected apps)
  and the same code masking as the tree.

- `functions` tool: the structured actions apps expose to assistants (Android 16+ AppFunctions), reached through
  `cmd app_function`, reserved to shell and root, so to adb: 99 on the Fold (Samsung Clock alarms and timers,
  Reminder, Notes, Calendar, Contacts, Gallery, My Files, Phone; some Google ones), without the screen and even with
  the phone locked. `list` shows them per app; `run` calls one by its short name with the app's parameters
  (`{"findAlarmsParams": {}}`; the app's error names a missing field). Reading is free; delete, accept or reject a
  call, block a number need `confirm=true`; making a call also needs the accord for that exact call; banking apps
  never. Android 17's "computer control" (agents acting on a virtual screen) exists but is closed by an allowlist of
  agents: not used.

### Changed

- `launch` of a screen whose app is already open on another page no longer fails with "brought to the front": it
  opens again closing the pages above the asked screen (`--activity-clear-top`), and says so.
- `act type` compares the field with the text after typing: ✓ only when it reads exactly the text (or the old
  content followed by it); a field that differs (autocorrection, length limit, another field) is a ✗ that stops the
  batch, so a following "Send" is never tapped on a wrong text; a suggestion added after the text is reported (~).
- A lock screen that Android itself keeps unlocked (Extend Unlock: trusted place or device, `dumpsys trust` reports
  `deviceLocked=0` for the current user) no longer blocks the agents: `look`, `act` and `capture` wake the phone,
  lift the lock screen (`KEYCODE_WAKEUP`, `wm dismiss-keyguard`), read the state again and go on, saying so in the
  response. A phone that is really locked is refused as before; no code is ever typed.
  A `look` that lifts it does not keep the screen on (only a gesture does), and an unreadable state after the lift
  is never taken for a lifted lock screen.

### Fixed

- Antigravity's review of `capture` and `logs`: password fields are blacked out on screenshots like codes; the UI
  tree is read before and after the screenshot, so a code that appears or goes away in between stays covered; a
  screenshot without masking (tree unreadable) needs its own `unmasked=true`, a `confirm=true` given for the folder
  or a protected app no longer allows it; a video is erased from the phone, never saved on the PC, when a banking,
  payment or identity app comes to the foreground while recording (checked after every tool and at `stop`); card
  numbers (Luhn) and IBANs (mod 97) masked in logs; a crash whose block has no process name takes the name of its
  still running pid, so a protected app keeps its reduced view; Android's own shell commands (`am`, `input`, `pm`…,
  also run by `app_process`) are no longer taken for another tool holding accessibility; native crashes that only
  differ by addresses (`0x…`) are grouped.
- Typing into a search field works: `act type` answered "no active input field" in the Settings search and the
  Galaxy Buds search, because only classes named `…EditText` counted as input fields while these are
  `AutoCompleteTextView`. The phone's screen reader now sends Android's own `isEditable` flag, and the
  `uiautomator dump` fallback also knows the usual subclasses (`AutoCompleteTextView`, `SearchAutoComplete`).
- `[N]` targets work again on the shared HTTP daemon: each call used to start from an empty view, because the MCP SDK
  2.x builds a new session object per request, so `act(target="[18]")` right after a `look` answered "no element
  list". Views are now keyed by the transport session id (`Mcp-Session-Id`), stable for the whole session; the 32
  most recent sessions are kept. When there really is no list yet, the message says why (`look` with `show=image` or
  `none` lists nothing) and what to do, and such a `look` says so too.
- The guardrail judges what actually receives the tap, not everything behind it: the phone's screen reader now sends
  each node's depth and drawing order, and only the clickable element drawn in front, its clickable ancestors and its
  own label are judged. A promotional banner passing under the Galaxy Store bottom bar ("Économisez jusqu'à 43 €")
  no longer blocks the "Menu" tab, by name or by coordinates; the banner stays guarded where it is visible, and a
  banner drawn in front of a button is still judged. A tree read without that information keeps the previous, wider
  rule.

## [0.8.0] - 2026-10-19

### Changed

- Sending, calling, paying, publishing and transferring need the user's accord bound to the EXACT action, on top of
  `confirm=true` (shared guardrail policy, version 2). The first confirmed attempt is refused with the action as the
  screen shows it (app, button, the header where the recipient appears, the text of the fields) and a single-use
  token valid 10 minutes; the gesture goes through only when sent again with `accord="<token>"`, after the user's yes.
  Any change in between (other conversation, edited text, other gesture) voids the token. Covered paths: tap,
  double tap, long press, tap-like swipe, unnamed send icons and unreadable points in messaging apps, Enter, call and
  other risky keys, typed line breaks, `open_url` payment links, and `launch` intents that call, send or pay (new
  `accord` parameter). Uninstalling, resetting and deleting for good keep `confirm=true` alone.
- `draft` returns the accord token for the draft it opened, with its exact summary, so sending it needs no extra
  round trip; a draft edited after that is refused.

### Added

- `messages` and `notifications` note what they read: a recipient found in a recently read text is flagged in the
  accord summary, and text that looks like instructions aimed at an AI gets a warning in the response (a signal
  only, never a block or a guarantee).
- `garde_fous.py`, the shared policy module, is embedded next to `garde-fous.json` (identical to the shared copy,
  checked by the tests).

### Security

- Supply chain hardened (OpenSSF): every GitHub Action pinned by commit SHA, no persisted checkout credentials, no
  template injection, no cache in release builds (zizmor clean); Dependabot keeps the actions and the `uv`
  dependencies up to date with a 7-day cooldown; OpenSSF Scorecard workflow and badge. The MCP registry publication
  is now a job of `publish.yml` instead of a separate `workflow_run` workflow.

## [0.7.2] - 2026-10-19

### Added

- `capture` tool, to show a problem to a support service: `screenshot` saves the current screen at full resolution
  (PNG, or JPEG when the name ends in `.jpg`) with security codes blacked out as on `look` images; `record` films the
  next `seconds` (default 30), `start` and `stop` film while gestures go on (Android's `screenrecord`, MP4, 720p,
  4 Mbit/s, 180 s at most, one recording at a time). The video is pulled to the PC then deleted from the phone; the
  response gives the path, the length and the size. Files go to `~\Downloads\Telephone` by default, with the same
  folder rules as `files pull`, and never overwrite. Videos cannot be masked: no recording starts while a banking,
  payment or identity app is in the foreground, and the response says codes may appear in the video. A screenshot
  of such an app, or one without code masking (UI tree unreadable), needs `confirm=true`. Black images (FLAG_SECURE,
  screen off) are reported, and so is a video shorter than the recording time (Android adds frames only when the
  screen changes, none while it is off). A recording still running when the server stops is stopped and saved.
  Before any screenshot or video, a sleeping screen on an unlocked phone is turned on (`KEYCODE_WAKEUP`, counted as an
  agent gesture and kept on like after `act`); a locked phone, screen on or off, is refused without capturing, with a
  message to ask the user to unlock it (the agent never types a code): no more black screenshots or empty videos.
- `logs` tool (read-only), to understand why an app crashed or misbehaves: `kind="crash"` groups the crash log one
  block per crash (time, package, Java exception and each `Caused by`, the top frame and the first app frames; native
  crashes with signal, cause and backtrace); `kind="anr"` lists "app not responding" events from Android's drop box
  (kept for days) and the event log, without duplicates, with their reason; `kind="recent"` gives the last `lines`
  log lines (200 by default, 2000 at most), for one app with `app` (resolved like `launch`; its running processes,
  those started earlier, and lines naming it; an uninstalled app by its full package name). `since` (`15m`, `2h`,
  `13:05`, `2026-10-19 13:05`, phone time) and `query` (case-insensitive, applied after masking) filter; newest
  last, about 30,000 characters. Any security code, tokens and secrets (known key prefixes, JWT, random hex or
  base64, `Bearer`, `password=`…), e-mail addresses and phone numbers are masked; stack frames are kept as is.
  Banking, payment and identity apps: `recent` is refused for them and their lines are left out of the general
  view; their crashes and ANRs show only exception types and app frames, no message.
- `logs kind="crash"`: identical crashes (same process, type and text once object hashes, pids, bracketed numbers
  and times are ignored) are shown as one block, `×N (first …, last …, pids …)`, placed at the newest one; the
  exception Android re-prints after "Couldn't report crash" (processes without a package) is dropped, and the
  "Error reporting crash" cause is one short line. 21 crashes, 19 of them identical, went from 22,500 to 2,100 characters.

### Fixed

- When another automation tool holds the phone's single accessibility connection (UiAutomation), such as the
  mobile-mcp server `com.mobilenext.mobilecli.DeviceServer` that stays alive 30 minutes, Appium UiAutomator2,
  uiautomator2/atx-agent or an instrumentation run, `look` and the gestures aimed by text now say so at once, with
  the tool and its pid: "Another automation tool is using the phone's accessibility connection (…, pid N): close it
  or stop it, then retry." One `ps` call, no more 3 to 4 seconds of `uiautomator dump` retries ending in a misleading
  "screen moving or protected". The other tool's process is never stopped automatically.

## [0.7.1] - 2026-10-19

### Added

- `act(then="changes")`: after the gestures, only what changed since the last element list (`+` added, `~` changed
  text, state or position beyond 10 px, `-` removed; unchanged elements counted, not repeated). Kept elements keep
  their `[N]`, new ones get fresh numbers, so the next `act` aims on the current screen. Full list, said in one line,
  when there is no previous list, the foreground app changed or more than 60 % of the elements differ. Codes stay
  masked (compared masked). About 97 % fewer characters on a 90-element settings screen after one toggle.

### Fixed

- Phone numbers (10 digits or more, or after `+`, such as `06 11 22 33 44`) are no longer masked as security codes
  (seen on a real helpline button); codes of 4 to 9 digits still are.
- Screenshot marks are larger (18 px on the 1280 px side, was 14) and easier to read.

## [0.7.0] - 2026-10-19

### Security

- Payment pages behind plain `https` links need `confirm=true` even when they open in the browser: revolut.me,
  paypal.me, paypal.com/paypalme (and /checkoutnow, /donate), cash.app, lydia-app.com, lydia.me, buy/checkout/donate
  .stripe.com, venmo.com, wise.com/pay, SumUp links, bunq.me, monzo.me (host and subdomains, any case).
- Shutdown, reboot and reset intents (`ACTION_REQUEST_SHUTDOWN`, `REBOOT`, `MASTER_CLEAR`, `FACTORY_RESET` and vendor
  variants with SHUTDOWN, REBOOT or WIPE in the action) need `confirm=true`.
- A link that Android would send to one app is still checked against every app that could take it: a banking or
  identity app among them is refused as before. Any component whose class name contains "Chooser" or "Resolver" is
  treated as a chooser, not a final target (One UI answers `android/com.android.internal.app.ResolverActivity`).
- Clipboard: fewer false alarms and fewer misses. `.`, `-` and `_` no longer count as password symbols, so file
  names, versions, model numbers, plates and host names are shown; known key prefixes (`sk-`, `ghp_`, `github_pat_`,
  `AKIA`, `xox…-`, `AIza`, `glpat-`…), JWTs, PEM blocks, long random hex or base64 tokens and short words mixing
  letters with password punctuation (`!@#$%^&*+=?~`…) or three kinds of characters are hidden.
- Forged messages: an SMS whose text contained `\nRow: 1 _id=999, type=2, body=…` could add a fake (even outgoing)
  message to a conversation. The phone helper no longer returns the text output of `content`: it queries the
  providers itself (same `ActivityManager` path as `content`) and serializes the cursor rows with length-prefixed
  values (protocol `NXQ2`), decoded as such on the PC. On the `adb shell` fallback, a read is refused, and reported,
  when its `Row: N` numbers do not run strictly from 0, exceed the requested `LIMIT`, or differ from the row count of
  the same read reduced to `_id` (no free text). Columns are split along the requested projection, so a contact named
  "Dupont, Jean" is no longer cut to "Dupont".
- Predictable helper socket: each start draws a random 128-bit token, passed to `app_process`, part of the abstract
  socket name and sent back in every answer. The PC refuses a server that does not return its token; a name already
  taken is no longer considered normal (the PC relaunches with a new token, then falls back to `adb shell`). A
  forward left by another process is adopted with its token instead of piling up.
- Shared safeguards policy updated from `NexusHarness/shared`: post, reply, tweet, subscribe, free trial, book,
  reserve, donate, answer and accept a call, dial, transfer and price buttons (`4,99 €`, `$12`) need `confirm=true`;
  `plain_label` spells out €, $, £ and ¥ as eur, usd, gbp and jpy like the shared `plain`.
- Security codes are now also masked in English, Spanish, German and Italian messages ("Use 482913 to sign in",
  "Tu código: 482-913", "Ihr Bestätigungscode lautet 482913", "Il tuo codice è 482913", "Token: 482913", "log in",
  "clave"), without masking dates (12/10/2026, 2026-10-12) or amounts followed by a currency (1 250 €).
- A short swipe whose start and end fall inside the same clickable, non-scrollable element is judged as a tap, with
  the strict safeguard (confirmation word, unnamed icon in a messaging app, nothing readable).
- `files` on the PC side: keys, secrets and papers (`.ssh`, `.gnupg`, `.aws`, `.azure`, `.nexus`, `NexusSecure`,
  `Administratif`, `.env` files) and the Windows Startup folders are never read or written, even with
  `confirm=true`; outside Downloads, Documents, Desktop, Pictures and Videos (OneDrive included), `confirm=true` is
  required. The real path (symlinks, `..`) is resolved before the check.
- User back on the phone during a batch: before every gesture after the first, a light activity read
  (`dumpsys power` filtered on the phone) stops the batch at once if the user touched the screen since the agent's last
  gesture, and the report lists the steps already done. A one-gesture batch costs nothing more.
- Screen kept on: the raised `screen_off_timeout` is now 5 minutes instead of 30 (Android counts it again from every
  injected gesture; always longer than the idle delay). A server killed outright leaves the phone unlocked 5 minutes
  at most. The 30-minute value set by older versions is still recognised and restored. During a long `look`-only
  phase, more than 3 minutes after the last gesture or poke, a screen that is on gets `KEYCODE_WAKEUP` (no visible
  effect, counted by Android as activity), recorded as an agent gesture, never as the user's touch.

### Added

- `look(marks=...)`: with `show=both`, the image carries small `[N]` badges (the element numbers of the list) at the
  top-left of each element, with a thin outline of its bounds. `auto` (default) numbers every element when there are
  21 or fewer, otherwise only the unnamed ones (icons without text or description); `all`; `none`. Drawn after the
  security codes are blacked out (a badge only covers, never reveals), never on an image that is refused, and not
  with `show=image` (no list for the numbers to refer to). About 4 ms for 80 elements on a Fold screenshot.
- `clipboard(action="read"|"write", text)`: reads the phone's clipboard (security codes masked like messages; a lone
  code, or a single word that looks like a password or a token, is never shown; says when it is empty or not text)
  or sets it without pasting, through the same scrcpy server used to type accents (started for the call, stopped
  after). Typing accents still gives the user their previous clipboard back.
- `launch(action, data, extras, confirm)`: opens a precise screen (`android.settings.WIFI_SETTINGS`, a deep link,
  extras as string, integer or boolean; `app` then limits the target to that app). The target is resolved first
  (`cmd package resolve-activity`), started by its exact component, and reported with the foreground read back.
  Calling, sending or paying directly (`CALL`, `RESPOND_VIA_MESSAGE`, uninstall and reset actions, payment actions
  such as `org.chromium.intent.action.PAY`, `upi:`/`bitcoin:`/`payto:`… links, auto-send extras) needs
  `confirm=true`; a banking, payment or identity app, as the resolved target or as one of the candidates of
  Android's chooser, is refused even with `confirm=true`. `act open_url` refuses payment links without `confirm=true`
  too.
- Tests that tool descriptions, titles and schema descriptions contain no French, that offline errors and refusals
  (phone absent, unknown target, step needing `confirm=true`, missing or invalid arguments, locked phone) are in
  English, and that the instructions and descriptions never compare the server with other tools.

- Typing accents and emoji without `install.ps1`: when the pinned scrcpy server (v5.0.1) is missing or altered, the
  server downloads it once from the official Genymobile/scrcpy GitHub release into `~/.nexus/nexus-android/tools`,
  checks it against the SHA-256 written in the code and writes it atomically. If the download fails or the digest
  differs, the step fails with a message giving the URL, the expected digest and the folder; nothing is typed, and
  the text is never transliterated.
- Windows installer for the public repository (`install.ps1`): uv environment under `~\.nexus\nexus-android\venv`
  (package copied, not editable), pinned scrcpy server, stdio registration with Codex (`~\.codex\config.toml`,
  previous `nexus-android` table replaced, file backed up first) and Antigravity (`~\.gemini\config\mcp_config.json`,
  backed up first) when they are installed, the `claude mcp add` command printed for Claude Code (no Claude CLI call),
  then `test.ps1`. No OneDrive, daemon supervisor or author-specific path; `-NoRegister`, `-SkipTests`, `-Live`.
- Python 3.12 and 3.13 support: `requires-python = ">=3.12"` (3.11 lacks the `type` statement); the CI runs
  `test.ps1 -Python 3.12|3.13|3.14` on Windows. `test.ps1 -Python X.Y` keeps a separate test environment per version.
- `server.json` lists `NEXUS_ANDROID_AWAKE_IDLE`.
- `messages(before=...)`: reads older messages (or older conversations) from the ISO date given at the end of the
  previous answer. Answers of `messages`, `notifications` and `files list` are capped at about 60,000 characters, cut
  between two messages or lines, and say how to read the rest.
- A call cancelled by the client (MCP `notifications/cancelled`, or the client disconnecting) stops the batch before
  its next step, stops a `wait` step, and stops waiting for the phone.

### Changed

- Private installer: Antigravity now gets nexus-android as a plugin (`~\.gemini\config\plugins\nexus-android`, with
  the skill and its own `mcp_config.json` pointing at the shared daemon with the token, written on the PC only), like
  the other Nexus tools. The old entry in the global `mcp_config.json` is removed after a backup; the plugin is
  enabled in `config.json` only while Antigravity is closed.
- `look` in about 0.17 s instead of 3 s over Wi-Fi: the phone helper keeps one accessibility connection open and
  returns the UI tree, the screenshot (JPEG made on the phone, already at the size sent to the agent) and the screen
  state with the fold posture in one exchange, instead of `uiautomator dump`, `screencap` and several `dumpsys`. The
  tree is read like `uiautomator dump` does (active window, visible nodes, bounds clipped to the display, same
  attributes), so the element list, numbering, masking and refusals do not change; the target check before each
  gesture uses it too. As with `uiautomator dump`, the tree waits for one second without accessibility events, but
  only after a change: a still screen is read at once, and a screen that never settles (video) is read after 3 s
  instead of failing. Read-only (no gesture, no global action); the user's accessibility services are not suspended.
  The connection is released before any `uiautomator dump` fallback, after 45 s without a screen read, and right after a read of a protected (banking or identity) app, whose security SDKs watch for an active accessibility connection.
- `phone`: model, Android version, boot id, fold posture and screen state are read in one shell command, and an
  already known link is no longer searched again: 0.19 s instead of 0.34 to 0.42 s per call over Wi-Fi (1 adb round
  trip instead of 4 or 5), 0.43 s instead of 0.51 to 0.57 s for the first call of a process.
- `info(kind="location")`: phone clock and known positions in one shell command, `dumpsys location` filtered on the
  phone: 0.11 to 0.15 s instead of 0.20 to 0.23 s.
- The SIM country (used to compare numbers) is read once per phone for all the sessions of the shared daemon,
  instead of once per session.
- Tool descriptions, parameter descriptions and every message returned to the model (results, per-step reports,
  refusals, errors, hints, warnings, element labels, phone, settings, info, files, messages and notifications
  outputs) are now in English, with the same meaning and the same guardrails. Data patterns stay multilingual: the
  shared safeguards file, keyword lists and regular expressions over screen text, SMS and notifications, Android UI
  labels and bank app names; the safeguards file's French screen descriptions are translated by the server.

- Quick start, `server.json` and client configs: `uvx nexus-android` (no more `--python 3.14`).
- Classifiers: Python 3.12 to 3.14, Telephony and AI topics; the unrelated "Testing" topic and the license
  classifier (redundant with the SPDX `license` field, PEP 639) removed.
- README: absolute image and link URLs (the demo image was broken on PyPI); exact language of the server (everything
  sent to the client in English); first-use download of the scrcpy server, and the one internet
  request in Privacy; files left on the phone (helpers kept; UI dump and `nexus-q-*`/`nexus-p-*` read folders deleted
  after each read) and a cleanup command that removes them all (`rm -rf /data/local/tmp/nexus-*`); public installer;
  shared daemon (`--http`, token, limits); warning that `adb tcpip 5555` is not encrypted; Performance section.
- `SECURITY.md`: what the daemon token does and does not protect against (local malware can use the ADB server on
  port 5037, which has no authentication), the phone helper's shell/root-only peer check and per-launch token, and
  the unencrypted `adb tcpip` mode.
- Shared policy file (`garde-fous.json`): comments made neutral (no names); no pattern or value changed. The public
  copy is embedded by the export with its SHA-256 (`vendored.sha256`), checked by a public CI workflow.
- Finding the phone over Wi-Fi: the last known address is tried first, then mDNS; the port scan runs only when the
  PC is on the same /24 network, checks each open port with an ADB handshake (`CNXN` answered by `CNXN`, `AUTH` or
  `STLS`) and tries 4 ports at most. A failed search is remembered for 120 s (a USB cable is still seen at once), and
  the screen-awake timer never scans.
- `launch` resolves the launcher activity (`cmd package resolve-activity`) and starts it with `am start -n`, `monkey`
  only as a fallback; the package list is cached for 60 s; the foreground app is polled every 0.25 s (5 s at most)
  instead of a fixed 2 s wait. `draft` polls the same way instead of waiting 2.5 s.
- The phone helper answers an error when a batch of reads takes more than 8 s (under the PC's 10 s, so a hung
  provider is reported as such, not as a lost link) and cancels the hung read, instead of blocking one of its 8
  threads for good.
- `Element.scrollable` is a typed field; the tap-like swipe check no longer relies on a French state label.
- MCP annotations: `files` is no longer idempotent (a repeated pull creates `name (1)`, `name (2)`) nor destructive
  (it never deletes or overwrites); `checkup` is destructive and not idempotent (`clean=true` clears caches).

### Fixed

- Wi-Fi lost during a read: about 3 minutes of waiting (60 s, three 30 s retries, then the `adb shell` fallback).
  Now a helper read waits 10 s at most and state reads 5 s; a link error goes up at once instead of falling back;
  after a timeout a Wi-Fi transport is dropped from adb and the next call looks for the phone again.
- The in-process lock of the shared daemon waited forever; it now gives up after 30 s with "phone busy", like the
  lock shared between servers.
- A refused step no longer marks the time of the agent's last gesture (a touch by the user just before could pass for
  the agent's at the next batch); only a gesture really sent does.
- `x,y` targets accept the `@540,1100` form printed by `look`.
- `checkup`: a short, empty or wrapped `df` output no longer crashes it; apps installed by hand (`installer=null`)
  are now listed as outside the stores.
- `settings brightness`: an unset (`null`) brightness no longer crashes the read; a non-numeric value for
  brightness or volume is refused instead of being read as 0.
- WhatsApp drafts no longer assume +33: the country code comes from the SIM card (`gsm.sim.operator.iso-country`,
  else the network's), with the national prefix of that country (libphonenumber table). Unknown country and a number
  without country code: refused with a clear message. Phone numbers are compared in the SIM country's national
  format.
- `phone/build.ps1` works when the helper compiles to a single class file.

## [0.6.2] - 2026-10-19

### Changed

- Server instructions sent to every MCP client are now in English and neutral ("the user"): no phone model, no
  mention of a shared policy between named agents. Same rules and flow as before. The startup test checks that the
  instructions stay under the 2048-character client limit and that nothing personal reaches `initialize` or
  `tools/list`.

## [0.6.1] - 2026-10-19

### Added

- Cable-free use without a shared Wi-Fi network: when the phone runs a hotspot (One UI `ap_br_swlan0` / `swlan0`)
  and the PC is connected to it, the address recorded at each USB connection is the hotspot address (`wlan0` still
  comes first). After `adb tcpip 5555`, the server finds the phone again over the hotspot once the cable is removed.
  README section for this setup.

## [0.6.0] - 2026-10-19

### Changed

- Message, contact, call log and calendar reads no longer start a Java process on the phone for each `content
  query` (about 1 s per wave of queries). At the first read the server pushes a 7 KB helper
  (`phone/NexusQuery.java`, built into `src/nexus_android/nexus-query.dex` by `phone/build.ps1`) to
  `/data/local/tmp` and starts it once with `app_process` under the shell identity, reached through `adb forward`
  on a local abstract socket: the scrcpy server's method (mobile-mcp's device server works the same way; DroidMind
  stays on plain `adb shell`). No app to install. It runs each query with the code of Android's own `content`
  command (`/system/framework/content.jar`), so the output is identical to the character. Measured on a Galaxy
  Fold over USB: conversation list 3.1 s → 0.07 s (0.14 s from a fresh process, 0.73 s when the helper must first
  be pushed and started), one conversation 2.1 s → 0.03 s.
- One port forward per phone, reused by every process and after a daemon restart.
- `install.ps1` no longer writes `[mcp_servers.nexus-android]` to Codex's `config.toml`: Codex gets the server from a
  personal Codex plugin.

### Security

- The helper is read-only (only `query` is served; insert, update, delete and call are refused), answers only
  connections from the shell user or root (adbd; kernel-checked peer credentials, which no app on the phone can
  have), and stops by itself after 10 minutes without a request. Each dex version has its own socket name, so an
  old helper is never taken for the current one; older ones are stopped and removed.
- If the helper cannot be started or answers badly, reads fall back to the 0.5 method (`adb shell`), with the same
  output and the same masking of security codes, and the helper is retried a minute later.

## [0.5.1] - 2026-10-19

### Security

- Shared policy (`garde-fous.json`) synced with NexusHarness: every "Réinitialiser…" / reset button needs
  `confirm=true` again, including the bare "Réinitialiser" confirmation button of One UI and Windows and
  "Réinitialiser les paramètres réseau". Only harmless resets stay free (filters, zoom, view, sort, search, layout,
  form, fields, text, selection, colours). This reverts the 0.5.0 narrowing, which let the final One UI reset button
  through without confirmation.

## [0.5.0] - 2026-10-19

### Changed

- `messages()` is about 5 times faster. Every `content query` starts a Java process on the phone (about 1 s), and
  the tool used to run them one after another: 34 for the conversation list, 7 to 11 per conversation. Queries now
  run in parallel on the phone inside a single `adb shell` (30 cost about as much as one), the phone returns only the
  last N rows (`LIMIT`), MMS parts and addresses are chained on the phone instead of going back to the PC, and
  contact names are cached for 10 minutes, shared by all sessions of the daemon. Measured on a Galaxy Fold over USB:
  conversation list 35 s → 4.6 s (3.1 s with names cached), one conversation 7-11 s → 2.1 s, with 4 images
  11.6 s → 3.3 s, by contact name 11.4 s → 4.3 s. Output is byte-for-byte identical, security codes still masked.
- `info(kind="calls")` reads only the last N calls and resolves their names in one exchange.
- `install.ps1` no longer registers the server with Claude Code and never calls a Claude CLI: Claude Code gets
  `nexus-android` from a Claude Code plugin (shared daemon URL, token read from an environment variable).
- Repository renamed to `pironjulien/NexusAndroid`; GitHub redirects the old address.
- Published on PyPI (`nexus-android`) and in the official MCP registry (`io.github.pironjulien/nexus-android`);
  the quick start installs with `uvx --python 3.14 nexus-android`.

### Security

- Shared policy (`garde-fous.json`) synced with NexusHarness: "reset" needs `confirm=true` only for the whole device
  ("Réinitialiser le téléphone", "Réinitialisation d'usine"); other "Réinitialiser…" buttons inside an app are free.

### Fixed

- `install.ps1`: without `claude` on the PATH, Claude Code was skipped on a new PC. Falls back to the `claude.exe`
  shipped with the Claude desktop app, like NexusClaude and NexusBrowser.

### Added

- Shared daemon mode: `nexus-android --http [port]` serves MCP Streamable HTTP on 127.0.0.1 (default port 16180),
  so Claude Code, Codex and Antigravity share one process instead of one per session. A bearer token is required
  (`NEXUS_MCP_TOKEN` or `NEXUS_MCP_TOKEN_FILE`, 32 characters or more); each MCP session keeps its own `[N]`
  numbering and conversation list, while the ADB link and the phone lock stay shared. Clients reconnect on their
  own after a daemon restart.
- `install.ps1` declares the daemon to the Nexus daemon supervisor and registers `nexus-android` by URL for Claude Code,
  Codex and Antigravity (instead of a stdio process per session).
- README: animated demo recorded from the real tool on a real phone (docs/assets/demo.webp).

## [0.4.1] - 2026-10-18

### Security

- Wiping, resetting or formatting the whole device now needs `confirm=true`: "Reset phone", "Reset device",
  "Reset tablet", "Reset PC", "Formater le téléphone", "Formater l'appareil", "Format phone" (shared policy). "Tout
  effacer", "Effacer tout" and "Tout supprimer" need it on a reset screen (factory reset, erase all data) and stay free
  elsewhere (calculator, notifications). One test per label.

## [0.4.0] - 2026-10-18 — Shared safeguard policy

Fixes from the 18/10 audit, aligned on the safeguard agreement between Claude and Antigravity.

### Security

- Confirmation labels now come from the policy file shared with the desktop tools (`garde-fous.json`, embedded copy;
  a test checks it is identical to the shared one in the author's workspace). Every listed form is caught, accents
  and case ignored: "Envoyez", "Payez", "Paiement", "Achetez", "Commandez", "Publish", "Purchase", "Checkout",
  "Virer" no longer pass without `confirm=true`. One test per pattern.
- A clickable icon with no name at all in a messaging, mail, social or phone app (often the send or call button,
  whose resource id does not always say so) needs `confirm=true`, `x,y` taps included.
- `look` no longer sends the image when the UI tree cannot be read (security codes could not be blacked out), unless
  `confirm=true`.
- `open_url` refuses a link that Android would open in a protected app (banking, payment, identity), or that offers
  one in its app chooser.
- The lock state and the foreground app are read in the same round trip as the UI tree, just before each targeted
  gesture: an app opened by the previous step of a batch is seen before the next one.

### Changed

- Aligned on the shared policy: deleting (to the trash), accepting, sharing, validating and allowing no longer need
  confirmation; formatting, cancelling a subscription and making a repository public do. Calling stays under
  confirmation (a real call on a phone; added to the shared policy). A generic
  "OK"/"Validate" needs it on a screen about a payment or a format. An explicit order from the user for a gesture
  counts as confirmation (tool descriptions and refusals say so).
- Protected apps are readable: `scroll` and `wait` are free in them; taps, typing and swipes need `confirm=true`
  (navigation on the user's order); a money or send button, or an unnamed icon, is refused there even with
  `confirm=true`: the user does it.
- Faster batches: phone state read once per `act` batch, in one adb round trip instead of three, then together with
  each UI read. Measured on a Galaxy Z Fold over Wi-Fi (6 steps): 28 → 8 adb round trips, 11.0 s → 9.9 s.

### Added

- Structured output (`outputSchema` and `structuredContent`) for `phone`, `info` and `settings`, next to the text.

## [0.3.2] - 2026-10-18

Prepared for the first release on PyPI and the official MCP registry.

### Added

- MCP tool annotations on every tool (`title`, `readOnlyHint`, `destructiveHint`, `idempotentHint`,
  `openWorldHint`), so clients can tell read-only tools from the ones that act.
- Startup test: the server answers `initialize` and `tools/list` with no phone and no adb, on Windows and on Linux
  (new Linux CI job), as MCP directories check it.
- PyPI packaging: project URLs, keywords, classifiers, `mcp-name` line for the official MCP registry, and a
  `publish.yml` workflow using Trusted Publishing (no token in the repository), triggered by a GitHub release.
- `glama.json` (maintainer claim on Glama).
- README: Privacy section (what is read, where it goes, what is stored, how to remove it); absolute image and file
  links so the README also renders on PyPI.
- README: quick start with a one-line `uvx` install straight from GitHub, Codex and JSON client configs, example
  prompts, architecture diagram, badges and banner.
- GitHub Actions workflow running `test.ps1` on Windows; `SECURITY.md` with private reporting.

### Changed

- README: "Part of the Nexus family" line with links to NexusWindows (Claude, Codex, Antigravity editions),
  NexusBrowser and their project pages.

## [0.3.1] - 2026-10-17 — First public release

### Changed

- Ready for anyone's phone: messages, docs and tool descriptions speak of "the user" instead of the author.
- `test.ps1` works from any copy of the repository: each checkout gets its own test environment (created on first
  run) and never touches the environment of the installed server.
- Docs and changelog in English; MIT license.

### Security

- Test fixtures anonymized (phone numbers, serial number, display identifier, Wi-Fi addresses, location, contact and
  computer names).
- Protected apps: the apps of the main French retail banks added (Crédit Agricole, BNP Paribas, Société Générale,
  Caisse d'Epargne, Banque Populaire, Crédit Mutuel, CIC, LCL), package names checked on Google Play.

## [0.3.0] - 2026-10-17 — More power once plugged in, safer over Wi-Fi

Everything goes through ADB, with no app on the phone.

### Added

- Typing any text, accents and emoji included: pasted through the clipboard by the scrcpy server (version and SHA-256
  pinned, downloaded by `install.ps1`), started for the paste then stopped; the previous clipboard is put back.
  Verified on the Fold ("Réponse été à ç ô 🧪" read back in the field).
- `notifications`: notifications on screen (app, time, title, text), codes masked; `all` adds ongoing ones; apps of
  recently dismissed notifications.
- `files`: shared storage only (`/sdcard`); list (newest first), pull to the PC (`~\Downloads\Telephone`), push to
  the phone; never overwrites, never deletes.
- `info`: last known location (accuracy, age, Maps link), recent calls, a contact's numbers, calendar.
- `settings`: read, or change then read back, Wi-Fi, Bluetooth, mobile data, location, NFC, do not disturb,
  brightness, media volume; turning Wi-Fi off is refused when the link goes through it.
- `phone` says whether the Fold is folded, half open or open, and whether it rebooted since the last contact.
- Screen kept on while the agents work: at the first gesture on a phone the user unlocked, the screen timeout goes
  to 30 min; 2 min after the last gesture of any agent, the original value comes back and the screen turns off (the
  phone locks again). The screen is left to the user if they are holding the phone. Original value saved once,
  shared by all servers, restored at startup after a crash. The agent never unlocks the phone.

### Security

- Link lost during a gesture: reported as `?` (effect unknown, look again before redoing), no longer as a plain
  failure that would invite a retry and a double send. "adb: device offline" is recognized.
- No gesture while the user is holding the phone: waits up to 10 s, then refuses.
- `x,y` targets refused if the Fold was folded or unfolded since the last image.
- All-black image (protected screen) reported, pointing to the readable elements.
- Other control tools left running on the phone (mobile-mcp, Appium, Shizuku, scrcpy) named by `checkup` and in the
  "UI tree unavailable" error.
- Guard on every gesture aimed at a spot (tap, typing, clearing, swipe, scroll), not only taps. The dangerous label is
  searched anywhere in the text ("Delete all", "Yes, send", "I accept"), accents and curly apostrophes included, with
  a longer list (order, pay, trash, allow, cancel subscription, share…).
- The target is judged on the screen read just before the gesture, not on the last `look`. A changed `[N]` is
  refused; nothing readable at the spot: refused without `confirm=true`. The clickable button around a label is
  judged too.
- Keys: closed list (back, home, recents, delete, ctrl+a, arrows, tab, volume…). Enter, call, hang up and any other
  `KEYCODE_*` need `confirm=true`, like a line break in `type`.
- Protected apps also when they share the screen (Fold); unknown foreground app: no gesture without `confirm=true`.
  Longer list of banking, payment, crypto, identity and authenticator apps, package names taken from Google Play and
  the Galaxy Store, plus a pattern safety net (bank, wallet, pay, crypto, auth).
- Typing refused into a password field, when no field has the focus, or when the lock state cannot be read.
- Codes masked more reliably: "482913, valid 10 min", letter-and-digit codes, 9 digits and more, a code alone under a
  notification title; masked before `query` and `wait`, and blacked out on the image.
- Only the owner's phone is driven (serial number recorded at the first USB connection). Emulators, TV boxes and other
  phones are ignored, and `wifi.json` is never rewritten with another device.
- One agent at a time drives the phone: lock shared by all servers (`~\.nexus\android.lock`), 30 s wait at most then
  a clear message. UI tree file private to each server, deleted as soon as read.

### Fixed

- Sleeping Wi-Fi link ("device offline"): reconnected (`adb reconnect offline`) before looking for the phone elsewhere.
- Truncated screenshot over Wi-Fi: retried up to three times.
- Phone not found: the message reminds that Android turns wireless debugging off after a reboot or a network change.
- "100%" was typed "100\%" and "%s" was impossible: typing now follows Android's `input text`.
- False successes: ✓ means the effect was read back; otherwise "~ sent, not verified". Failures of `launch`,
  `open_url` and `draft` reported.
- `draft(to="36179")` taken for a conversation, target "12" taken for `[12]`: only "[N]" designates a conversation or
  an element.
- Type checking (Pyright) added to `test.ps1`.
- Wi-Fi reconnection stuck when the wireless debugging port changed: the stale address is dropped and the address
  announced over mDNS is used.

## [0.2.1] - 2026-10-14

### Fixed

- RCS groups shown as `…@rcs.google.com`: members found from the addresses of the thread's messages, and sender named
  for each message received in a group.
- Conversations missing from the Google Messages list (archived or trashed) labelled as hidden in the app.

## [0.2.0] - 2026-10-14

### Added

- `messages(contact="Alice")`: conversation found by contact name, up to 500 messages.
- MMS/RCS photos attached when reading (`images`, 4 by default, 12 at most); videos, sounds and files reported.
- `draft` accepts a contact name; sending only after an explicit "send" from the user for that draft (tap Send with
  `confirm=true`).
- Wi-Fi: if the wireless debugging port changed, the new port is searched on the phone's address (about 5 s) and
  recorded.

### Fixed

- Contact name polluted by columns added by the Android provider.
- The SMIL part of MMS (layout) is no longer reported as an attachment.

## [0.1.1] - 2026-10-14

### Fixed

- Cable-free Wi-Fi: One UI does not announce the phone over mDNS. At each USB connection, the server records its Wi-Fi
  address and adbd's TLS port (`~\.nexus\nexus-android\wifi.json`), then reconnects to it once the cable is removed.
- Other Android devices on the network (TV box) ignored when the known phone is reachable; `NEXUS_ANDROID_SERIAL`
  accepts a Wi-Fi address and connects to it.

## [0.1.0] - 2026-10-14

### Added

- MCP server `nexus-android`, shared by Claude Code, Codex and Antigravity: `phone`, `look`, `act`, `launch`,
  `messages`, `draft`, `checkup`.
- ADB link over USB first, then local Wi-Fi with a paired phone, found over mDNS.
- Capture of the Fold's active display, inner or outer, and numbered UI tree with coordinates in the image.
- SMS and RCS/MMS read through Android's messaging provider; contacts resolved and security codes masked.
- Replies prepared without sending: SMS/RCS in the default SMS app, or WhatsApp, accents included.
- Safeguards: confirmation required for irreversible buttons, financial and identity apps read-only, password fields
  excluded, no gesture on a locked phone.
- `install.ps1`: environment outside the sources, registration in the three clients, tests and `-Live` run on the
  phone.

[Unreleased]: https://github.com/pironjulien/NexusAndroid/compare/v1.7.0...HEAD
[1.7.0]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.13...v1.7.0
[1.6.13]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.12...v1.6.13
[1.6.12]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.11...v1.6.12
[1.6.11]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.10...v1.6.11
[1.6.10]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.9...v1.6.10
[1.6.9]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.8...v1.6.9
[1.6.8]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.7...v1.6.8
[1.6.7]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.6...v1.6.7
[1.6.6]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.5...v1.6.6
[1.6.5]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.4...v1.6.5
[1.6.4]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.3...v1.6.4
[1.6.3]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.2...v1.6.3
[1.6.2]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.1...v1.6.2
[1.6.1]: https://github.com/pironjulien/NexusAndroid/compare/v1.6.0...v1.6.1
[1.6.0]: https://github.com/pironjulien/NexusAndroid/compare/v1.5.5...v1.6.0
[1.5.5]: https://github.com/pironjulien/NexusAndroid/compare/v1.5.4...v1.5.5
[1.5.4]: https://github.com/pironjulien/NexusAndroid/compare/v1.5.3...v1.5.4
[1.5.3]: https://github.com/pironjulien/NexusAndroid/compare/v1.5.2...v1.5.3
[1.5.2]: https://github.com/pironjulien/NexusAndroid/compare/v1.5.1...v1.5.2
[1.5.1]: https://github.com/pironjulien/NexusAndroid/compare/v1.5.0...v1.5.1
[1.5.0]: https://github.com/pironjulien/NexusAndroid/compare/v1.4.1...v1.5.0
[1.4.1]: https://github.com/pironjulien/NexusAndroid/compare/v1.4.0...v1.4.1
[1.4.0]: https://github.com/pironjulien/NexusAndroid/compare/v1.3.0...v1.4.0
[1.3.0]: https://github.com/pironjulien/NexusAndroid/compare/v1.2.4...v1.3.0
[1.2.4]: https://github.com/pironjulien/NexusAndroid/compare/v1.2.3...v1.2.4
[1.2.3]: https://github.com/pironjulien/NexusAndroid/compare/v1.2.2...v1.2.3
[1.2.2]: https://github.com/pironjulien/NexusAndroid/compare/v1.2.1...v1.2.2
[1.2.1]: https://github.com/pironjulien/NexusAndroid/compare/v1.2.0...v1.2.1
[1.2.0]: https://github.com/pironjulien/NexusAndroid/compare/v1.1.3...v1.2.0
[1.1.3]: https://github.com/pironjulien/NexusAndroid/compare/v1.1.2...v1.1.3
[1.1.2]: https://github.com/pironjulien/NexusAndroid/compare/v1.1.1...v1.1.2
[1.1.1]: https://github.com/pironjulien/NexusAndroid/compare/v1.1.0...v1.1.1
[1.1.0]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.16...v1.1.0
[1.0.16]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.15...v1.0.16
[1.0.15]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.14...v1.0.15
[1.0.14]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.13...v1.0.14
[1.0.13]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.12...v1.0.13
[1.0.12]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.11...v1.0.12
[1.0.11]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.10...v1.0.11
[1.0.10]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.9...v1.0.10
[1.0.9]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.8...v1.0.9
[1.0.8]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.7...v1.0.8
[1.0.7]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.6...v1.0.7
[1.0.6]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.5...v1.0.6
[1.0.5]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.4...v1.0.5
[1.0.4]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.3...v1.0.4
[1.0.3]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.2...v1.0.3
[1.0.2]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.1...v1.0.2
[1.0.1]: https://github.com/pironjulien/NexusAndroid/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.28.0...v1.0.0
[0.28.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.27.0...v0.28.0
[0.27.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.26.0...v0.27.0
[0.26.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.25.7...v0.26.0
[0.25.7]: https://github.com/pironjulien/NexusAndroid/compare/v0.25.6...v0.25.7
[0.25.6]: https://github.com/pironjulien/NexusAndroid/compare/v0.25.5...v0.25.6
[0.25.5]: https://github.com/pironjulien/NexusAndroid/compare/v0.25.4...v0.25.5
[0.25.4]: https://github.com/pironjulien/NexusAndroid/compare/v0.25.3...v0.25.4
[0.25.3]: https://github.com/pironjulien/NexusAndroid/compare/v0.25.2...v0.25.3
[0.25.2]: https://github.com/pironjulien/NexusAndroid/compare/d4ef999...v0.25.2
[0.25.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.25.0...d4ef999
[0.25.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.24.2...v0.25.0
[0.24.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.24.1...v0.24.2
[0.24.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.24.0...v0.24.1
[0.24.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.22...v0.24.0
[0.23.22]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.21...v0.23.22
[0.23.21]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.20...v0.23.21
[0.23.20]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.19...v0.23.20
[0.23.19]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.18...v0.23.19
[0.23.18]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.17...v0.23.18
[0.23.17]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.16...v0.23.17
[0.23.16]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.15...v0.23.16
[0.23.15]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.14...v0.23.15
[0.23.14]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.13...v0.23.14
[0.23.13]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.12...v0.23.13
[0.23.12]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.11...v0.23.12
[0.23.11]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.10...v0.23.11
[0.23.10]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.9...v0.23.10
[0.23.9]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.8...v0.23.9
[0.23.8]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.7...v0.23.8
[0.23.7]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.6...v0.23.7
[0.23.6]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.5...v0.23.6
[0.23.5]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.4...v0.23.5
[0.23.4]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.3...v0.23.4
[0.23.3]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.2...v0.23.3
[0.23.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.1...v0.23.2
[0.23.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.23.0...v0.23.1
[0.23.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.10...v0.23.0
[0.22.10]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.9...v0.22.10
[0.22.9]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.8...v0.22.9
[0.22.8]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.7...v0.22.8
[0.22.7]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.6...v0.22.7
[0.22.6]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.5...v0.22.6
[0.22.5]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.4...v0.22.5
[0.22.4]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.3...v0.22.4
[0.22.3]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.2...v0.22.3
[0.22.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.1...v0.22.2
[0.22.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.22.0...v0.22.1
[0.22.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.21.0...v0.22.0
[0.21.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.20.3...v0.21.0
[0.20.3]: https://github.com/pironjulien/NexusAndroid/compare/v0.20.2...v0.20.3
[0.20.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.20.1...v0.20.2
[0.20.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.20.0...v0.20.1
[0.20.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.19.0...v0.20.0
[0.19.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.18.0...v0.19.0
[0.18.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.17.0...v0.18.0
[0.17.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.16.2...v0.17.0
[0.16.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.16.1...v0.16.2
[0.16.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.16.0...v0.16.1
[0.16.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.15.0...v0.16.0
[0.15.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.14.2...v0.15.0
[0.14.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.14.1...v0.14.2
[0.14.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.14.0...v0.14.1
[0.14.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.13.1...v0.14.0
[0.13.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.13.0...v0.13.1
[0.13.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.12.1...v0.13.0
[0.12.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.12.0...v0.12.1
[0.12.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.11.0...v0.12.0
[0.11.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.10.0...v0.11.0
[0.10.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.12...v0.10.0
[0.9.12]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.11...v0.9.12
[0.9.11]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.10...v0.9.11
[0.9.10]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.9...v0.9.10
[0.9.9]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.8...v0.9.9
[0.9.8]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.7...v0.9.8
[0.9.7]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.6...v0.9.7
[0.9.6]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.5...v0.9.6
[0.9.5]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.4...v0.9.5
[0.9.4]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.3...v0.9.4
[0.9.3]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.2...v0.9.3
[0.9.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.1...v0.9.2
[0.9.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.9.0...v0.9.1
[0.9.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.8.0...v0.9.0
[0.8.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.7.2...v0.8.0
[0.7.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.7.1...v0.7.2
[0.7.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.7.0...v0.7.1
[0.7.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.6.2...v0.7.0
[0.6.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.6.1...v0.6.2
[0.6.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.6.0...v0.6.1
[0.6.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.5.1...v0.6.0
[0.5.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.4.1...v0.5.1
[0.5.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.4.1...v0.5.1
[0.4.1]: https://github.com/pironjulien/NexusAndroid/compare/v0.4.0...v0.4.1
[0.4.0]: https://github.com/pironjulien/NexusAndroid/compare/v0.3.1...v0.4.0
[0.3.2]: https://github.com/pironjulien/NexusAndroid/compare/v0.3.1...v0.4.0
[0.3.1]: https://github.com/pironjulien/NexusAndroid/releases/tag/v0.3.1
[0.3.0]: https://github.com/pironjulien/NexusAndroid/releases/tag/v0.3.1
[0.2.1]: https://github.com/pironjulien/NexusAndroid/releases/tag/v0.3.1
[0.2.0]: https://github.com/pironjulien/NexusAndroid/releases/tag/v0.3.1
[0.1.1]: https://github.com/pironjulien/NexusAndroid/releases/tag/v0.3.1
[0.1.0]: https://github.com/pironjulien/NexusAndroid/releases/tag/v0.3.1
