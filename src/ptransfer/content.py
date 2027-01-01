"""Reading contacts, messages and call logs through Android's content providers.

``adb shell content query`` runs as the *shell* user, which on stock builds
holds READ_CONTACTS / READ_SMS / READ_CALL_LOG. That is what makes a
PC-side export possible with no app installed on the phone. It is not
universal - some builds (and most of Android 14+ on some OEMs) restrict it -
so every reader here reports failure cleanly and the caller falls back to the
companion app.
"""

from __future__ import annotations

import re
from dataclasses import dataclass
from typing import Iterable, Sequence
from xml.etree import ElementTree

# `content query` prints: "Row: 0 _id=1, address=+44700900000, body=hi, there"
# Values can contain commas, so split only where the next token looks like a
# new column name.
_ROW_SPLIT = re.compile(r",\s+(?=[A-Za-z_][A-Za-z0-9_]*=)")
_ROW_PREFIX = re.compile(r"^Row: *(\d+) ", re.MULTILINE)

CONTACT_DATA_URI = "content://com.android.contacts/data"
MMS_URI = "content://mms"
CONTACTS_URI = "content://com.android.contacts/contacts"
SMS_URI = "content://sms"
CALLS_URI = "content://call_log/calls"

# The free-text column goes last: everything after its "name=" is then the value,
# whatever commas, equals signs or line breaks somebody typed into it.
SMS_COLUMNS = ("date", "date_sent", "type", "read", "thread_id", "address", "subject", "body")
# Better still: the message as hex, which nothing typed in it can confuse.
SMS_HEX_COLUMNS = (*SMS_COLUMNS[:-1], "hex(body)")
CALL_COLUMNS = ("date", "duration", "type", "number", "name")
CONTACT_COLUMNS = ("lookup", "display_name")
CONTACT_DATA_COLUMNS = ("lookup", "mimetype", "data2", "data3", "data4", "display_name", "data1")


@dataclass
class ProviderError(Exception):
    message: str
    raw: str = ""

    def __str__(self) -> str:  # pragma: no cover - trivial
        return self.message


# Characters XML cannot carry at all, not even escaped.
_XML_ILLEGAL = re.compile("[\\x00-\\x08\\x0b\\x0c\\x0e-\\x1f\\ud800-\\udfff\\ufffe\\uffff]")


def parse_rows(text: str) -> list[dict[str, str]]:
    """Parse output whose columns are not known in advance.

    Best effort: a value containing ", word=" is indistinguishable from the
    next column. Use :func:`parse_projected` wherever the columns are chosen.
    """
    rows: list[dict[str, str]] = []
    for chunk in _split_rows(text):
        row: dict[str, str] = {}
        for part in _ROW_SPLIT.split(chunk):
            key, sep, value = part.partition("=")
            if sep:
                row[key.strip()] = "" if value == "NULL" else value
        if row:
            rows.append(row)
    return rows


def parse_projected(text: str, columns: Sequence[str]) -> list[dict[str, str]]:
    """Parse output produced with ``--projection``, where the order is known."""
    rows: list[dict[str, str]] = []
    for chunk in _split_rows(text, first=columns[0]):
        row: dict[str, str] = {}
        rest = chunk[len(columns[0]) + 1 :]
        for column, following in zip(columns, columns[1:]):
            value, sep, rest = rest.partition(f", {following}=")
            if not sep:
                break
            row[column] = value
        else:
            row[columns[-1]] = rest
        rows.append({c: "" if row.get(c, "NULL") == "NULL" else row[c] for c in columns})
    return rows


def _split_rows(text: str, first: str = "") -> list[str]:
    """Cut the output into rows, keeping line breaks inside values.

    A value may contain line breaks, so a row ends only where the *next* row
    number appears at the start of a line - not at the end of the line.
    """
    starts = []
    for m in _ROW_PREFIX.finditer(text):
        if int(m.group(1)) == len(starts) and text.startswith(first, m.end()):
            starts.append(m)
    ends = [m.start() for m in starts[1:]] + [len(text)]
    return [text[m.end() : end].rstrip("\r\n") for m, end in zip(starts, ends)]


def has_rows(text: str) -> bool:
    return bool(_ROW_PREFIX.match(text))


def check_provider_output(res_output: str) -> None:
    """Raise :class:`ProviderError` when the shell was refused.

    Only meaningful for output with no rows: messages are allowed to contain
    the words "permission denial".
    """
    low = res_output.lower()
    if "security exception" in low or "securityexception" in low or "permission denial" in low:
        raise ProviderError(
            "The phone refused to share this over USB (permission denied for the shell user).",
            res_output,
        )
    if "unable to resolve" in low or "does not exist" in low or "could not find provider" in low:
        raise ProviderError("This phone has no provider for that data.", res_output)
    if "error while accessing provider" in low:
        raise ProviderError("The phone hit an error reading this.", res_output)


def _kind(mimetype: str) -> str:
    return mimetype.rsplit("/", 1)[-1]


# Android's own type numbers for a phone line -> vCard's words for them.
_PHONE_TYPES = {"1": "HOME", "2": "CELL", "3": "WORK", "4": "WORK,FAX", "5": "HOME,FAX", "6": "PAGER"}
_PLACE_TYPES = {"1": "HOME", "2": "WORK"}


def rows_to_vcard(rows: Iterable[dict[str, str]]) -> tuple[str, int]:
    """Build vCards from the contact data table. Returns (text, people).

    Built here because the phone will not do it: Android's own vCard export is
    only offered to apps, not to adb. One input row is one *detail* - a number,
    an address, a note - and the lookup key says whose it is.
    """
    people: dict[str, list[dict[str, str]]] = {}
    for row in rows:
        people.setdefault(row.get("lookup", ""), []).append(row)

    out: list[str] = []
    count = 0
    for details in people.values():
        lines: list[str] = []
        structured = ""
        for d in details:
            value = d.get("data1", "")
            kind = _kind(d.get("mimetype", ""))
            if kind == "name":
                # data2 is the given name and data3 the family name.
                structured = f"{escape_vcard(d.get('data3', ''))};{escape_vcard(d.get('data2', ''))};;;"
                continue
            if not value:
                continue
            safe = escape_vcard(value)
            if kind == "phone_v2":
                lines.append(f"TEL;TYPE={_PHONE_TYPES.get(d.get('data2', ''), 'VOICE')}:{safe}")
            elif kind == "email_v2":
                lines.append(f"EMAIL;TYPE={_PLACE_TYPES.get(d.get('data2', ''), 'INTERNET')}:{safe}")
            elif kind == "postal-address_v2":
                lines.append(f"ADR;TYPE={_PLACE_TYPES.get(d.get('data2', ''), 'HOME')}:;;{safe};;;;")
            elif kind == "organization":
                lines.append(f"ORG:{safe}")
                if d.get("data4"):
                    lines.append(f"TITLE:{escape_vcard(d['data4'])}")
            elif kind == "note":
                lines.append(f"NOTE:{safe}")
            elif kind == "website":
                lines.append(f"URL:{safe}")
            elif kind == "nickname":
                lines.append(f"NICKNAME:{safe}")
            elif kind == "contact_event" and d.get("data2") == "3":  # 3 = birthday
                lines.append(f"BDAY:{safe}")
        name = next((d["display_name"] for d in details if d.get("display_name")), "")
        if not name and not lines:
            continue
        lines = list(dict.fromkeys(lines))  # the same number often comes from two accounts
        out += [
            "BEGIN:VCARD",
            "VERSION:3.0",
            f"FN:{escape_vcard(name)}",
            f"N:{structured or escape_vcard(name) + ';;;;'}",
            *lines,
            "END:VCARD",
        ]
        count += 1
    return "\r\n".join(out) + ("\r\n" if out else ""), count


def escape_vcard(value: str) -> str:
    return value.replace("\\", "\\\\").replace(";", "\\;").replace(",", "\\,").replace("\r\n", "\n").replace("\n", "\\n")


def decode_hex_body(rows: list[dict[str, str]]) -> list[dict[str, str]]:
    for row in rows:
        row["body"] = bytes.fromhex(row.pop("hex(body)", "")).decode("utf-8", "replace")
    return rows


def _xml(tag: str, item: str, rows: list[dict[str, object]]) -> str:
    root = ElementTree.Element(tag, count=str(len(rows)))
    for row in rows:
        attrs = {k: _XML_ILLEGAL.sub("", str(v)) for k, v in row.items()}
        ElementTree.SubElement(root, item, attrs)
    ElementTree.indent(root)
    return '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n' + ElementTree.tostring(
        root, encoding="unicode"
    )


def sms_to_xml(messages: list[dict]) -> str:
    """Messages in the file format of the free 'SMS Backup & Restore' app.

    Only an app on the phone may write messages, and that one is widely used
    and reads this format, so nobody is stuck waiting for an app of our own.
    """
    return _xml(
        "smses",
        "sms",
        [
            {
                "protocol": 0,
                "address": m.get("address", ""),
                "date": m.get("date", 0),
                "type": m.get("type") or 1,
                "subject": m.get("subject") or "null",
                "body": m.get("body", ""),
                "toa": "null",
                "sc_toa": "null",
                "service_center": "null",
                "read": m.get("read", 1),
                "status": -1,
                "locked": 0,
                "date_sent": m.get("date_sent", 0),
            }
            for m in messages
        ],
    )


def calls_to_xml(calls: list[dict]) -> str:
    """The call log, for the same app."""
    return _xml(
        "calls",
        "call",
        [
            {
                "number": c.get("number", ""),
                "duration": c.get("duration", 0),
                "date": c.get("date", 0),
                "type": c.get("type") or 1,
                "presentation": 1,
                "contact_name": c.get("name", ""),
            }
            for c in calls
        ],
    )


def normalise_sms(rows: list[dict[str, str]]) -> list[dict[str, object]]:
    out: list[dict[str, object]] = []
    for r in rows:
        out.append(
            {
                "address": r.get("address", ""),
                "date": _int(r.get("date")),
                "date_sent": _int(r.get("date_sent")),
                "type": _int(r.get("type")),  # 1 inbox, 2 sent
                "read": _int(r.get("read")),
                "subject": r.get("subject", ""),
                "body": r.get("body", ""),
                "thread_id": _int(r.get("thread_id")),
            }
        )
    out.sort(key=lambda m: m.get("date") or 0)
    return out


def normalise_calls(rows: list[dict[str, str]]) -> list[dict[str, object]]:
    out: list[dict[str, object]] = []
    for r in rows:
        out.append(
            {
                "number": r.get("number", ""),
                "name": r.get("name", ""),
                "date": _int(r.get("date")),
                "duration": _int(r.get("duration")),
                "type": _int(r.get("type")),  # 1 in, 2 out, 3 missed
            }
        )
    out.sort(key=lambda c: c.get("date") or 0)
    return out


def _int(value) -> int:
    try:
        return int(str(value).strip())
    except (TypeError, ValueError):
        return 0
