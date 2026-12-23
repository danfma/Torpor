# Filters for scripts/release-notes.sh. The input is untrusted text (PR titles and bodies).
#
#   -v mode=extract   prints the breaking section of a PR body: a "## Breaking" or
#                     "## Breaking Change" section, or a paragraph or list item that starts with
#                     "**Breaking:**" or "BREAKING CHANGE:". Headings in it become bold text.
#   -v mode=escape    prints each line with HTML escaped outside code spans.
#
# Code fences are rewritten by this file, at the left margin and always closed, and any other line
# that would open one is defused: what is treated as code here is code in the output. Everywhere
# else HTML comments are dropped, "<" is escaped and "@name" mentions nobody, so that nothing can
# hide or restyle what follows it.
#
# In mode=extract the body is named twice: the first reading keeps the lines, because a "<!--"
# opens a comment only if it can close. One that starts a line may close anywhere later; one inside
# a line only in the same paragraph. When a "**Breaking:**" paragraph stops before more text,
# "truncated" goes to stderr. A backtick without a partner on its line may open a code span
# that ends on a later one, so the rest of that paragraph is escaped whole.

# The line without HTML comments and with "<" escaped, both outside code spans.
function safe(text,    out, ticks, rest, end, at, whole) {
  out = ""
  whole = text

  while (text != "") {
    if (comment) {
      at = index(text, "-->")

      if (!at) {
        return out
      }

      text = substr(text, at + 3)
      comment = 0
    } else if (text ~ /^\\</) {
      # Already escaped by the author: a backslash before the entity would show the entity.
      out = out "&lt;"
      text = substr(text, 3)
    } else if (match(text, /^<https?:\/\/[^ \t<>`]*>/)) {
      out = out substr(text, 2, RLENGTH - 2)
      text = substr(text, RLENGTH + 1)
    } else if (match(text, /^https?:\/\/[^ \t<>`)]*/)) {
      # An "@" in a URL mentions nobody, and anything inserted there would break the link.
      out = out substr(text, 1, RLENGTH)
      text = substr(text, RLENGTH + 1)
    } else if (text ~ /^\\[`\\]/) {
      # An escaped backtick opens no code span.
      out = out substr(text, 1, 2)
      text = substr(text, 3)
    } else if (match(text, /^`+/)) {
      ticks = substr(text, 1, RLENGTH)
      rest = substr(text, RLENGTH + 1)
      end = unpaired ? 0 : closing(rest, ticks)
      out = out ticks

      if (!end) {
        unpaired = 1
      }

      if (end) {
        out = out substr(rest, 1, end + length(ticks) - 1)
        rest = substr(rest, end + length(ticks))
      }

      text = rest
    } else if (index(text, "<!--") == 1 && !unpaired && can_close(text, whole)) {
      comment = 1
      text = substr(text, 5)
    } else if (text ~ /^@[A-Za-z0-9]/ && out !~ /[A-Za-z0-9]$/) {
      out = out "@&#8203;"
      text = substr(text, 2)
    } else {
      out = out (substr(text, 1, 1) == "<" ? "&lt;" : substr(text, 1, 1))
      text = substr(text, 2)
    }
  }

  return out
}

# Escapes the start of a line that Markdown would read as a code fence, also inside a quote or a list.
function defused(text,    start, run, rest_of_run) {
  # Indented code, which shows the backticks as they are.
  if (!in_list && text ~ /^    /) {
    return text
  }

  if (!match(text, /^[ \t]*(([-*+>]|[0-9]+[.)])[ \t]*)*(```|~~~)/)) {
    return text
  }

  start = RLENGTH - 2
  run = substr(text, start)

  # Backticks with another backtick later on the line are inline code.
  if (run ~ /^`/) {
    rest_of_run = run
    sub(/^`+/, "", rest_of_run)

    if (index(rest_of_run, "`")) {
      return text
    }
  }

  return substr(text, 1, start - 1) "\\" run
}

# Whether the comment that starts `text`, the end of the line `whole`, is closed later.
function can_close(text, whole,    starts_line, at) {
  if (index(text, "-->")) {
    return 1
  }

  starts_line = substr(whole, 1, length(whole) - length(text)) ~ /^[ \t]*$/

  if (starts_line) {
    return FNR < last_close
  }

  for (at = FNR + 1; at <= total; at++) {
    # A blank line, a heading, a fence or a list item ends the paragraph.
    if (body[at] ~ /^[ \t\r]*$/ || body[at] ~ /^ ? ? ?(#+([ \t]|$)|```|~~~)/ || is_item(body[at])) {
      return 0
    }

    if (index(body[at], "-->")) {
      return 1
    }
  }

  return 0
}

# Removes up to `width` columns of leading blanks and keeps the other tabs.
function dedent_raw(text, width,    column) {
  column = 0

  while (column < width && text ~ /^[ \t]/) {
    column += substr(text, 1, 1) == "\t" ? 4 - column % 4 : 1
    text = substr(text, 2)
  }

  return text
}

# Tabs as the spaces up to the next column of four, so that indentation can be measured.
function untabbed(text,    at) {
  while ((at = index(text, "\t"))) {
    text = substr(text, 1, at - 1) substr("    ", (at - 1) % 4 + 1) substr(text, at + 1)
  }

  return text
}

# Where a run of exactly as many backticks as `ticks` starts, or 0.
function closing(text, ticks,    offset) {
  offset = 0

  while (match(text, /`+/)) {
    if (RLENGTH == length(ticks)) {
      return offset + RSTART
    }

    offset += RSTART + RLENGTH - 1
    text = substr(text, RSTART + RLENGTH)
  }

  return 0
}

function emit(text) {
  # Blank lines inside a fence are code; elsewhere a run of them is one.
  if (text ~ /^[ \t]*$/ && is_fence && !opens_fence) {
    print ""
    return
  }

  if (text ~ /^[ \t]*$/) {
    blank = printed
    return
  }

  if (blank) {
    print ""
    blank = 0
  }

  print text
  printed = 1
}

# Removes up to `width` leading spaces.
function dedent(text, width) {
  while (width-- > 0) {
    sub(/^ /, "", text)
  }

  return text
}

function indent_of(text) {
  match(text, /^[ \t]*/)
  return RLENGTH
}

# A line of "=" or "-" would turn the line before it into a heading.
function without_underline(text) {
  return !is_fence && text ~ /^[ \t]*(=+|-+)[ \t]*$/ ? "" : text
}

function is_item(text) {
  return text ~ /^[ \t]*([-*+]|[0-9]+[.)])[ \t]/
}

mode == "extract" && NR == FNR {
  body[FNR] = $0
  total = FNR

  if (index($0, "-->")) {
    last_close = FNR
  }

  next
}

mode == "escape" {
  unpaired = 0
  print defused(safe($0))
  next
}

{
  sub(/\r$/, "")
  raw = $0
  $0 = untabbed($0)
  is_fence = 0
  opens_fence = 0

  # A fence opened in a list item ends with the item, closed or not.
  if (fence != "" && fence_in_item && $0 !~ /^[ \t]*$/ && indent_of($0) < fence_indent) {
    if (state != "") {
      emit(fence)
    }

    fence = ""
  }

  if (fence == "") {
    # A backtick fence with another backtick on its line is inline code, not a fence.
    if (!comment && match($0, /^[ \t]*(([-*+]|[0-9]+[.)])[ \t]+)?(```+|~~~+)/)) {
      line = substr($0, 1, RLENGTH)
      info = substr($0, RLENGTH + 1)
      match(line, /(`+|~+)$/)

      # Four columns in, outside a list, is indented code and no fence.
      if ((substr(line, RSTART, 1) == "~" || index(info, "`") == 0) &&
          (RSTART <= 4 || in_list || is_item($0))) {
        fence = substr(line, RSTART)
        fence_indent = RSTART - 1
        fence_in_item = is_item($0) || (fence_indent >= 2 && in_list)
        line = fence info
        is_fence = 1
        opens_fence = 1
      }
    }
  } else {
    is_fence = 1
    line = dedent($0, fence_indent)

    if (indent_of(line) <= 3) {
      stripped = line
      sub(/^[ \t]*/, "", stripped)
      sub(/[ \t]*$/, "", stripped)

      if (index(stripped, fence) == 1 && stripped ~ /^(`+|~+)$/) {
        fence = ""
      }
    }

    # Tabs were only expanded to measure: code keeps them.
    line = dedent_raw(raw, fence_indent)
  }

  if (is_fence || $0 ~ /^[ \t]*$/ || is_item($0)) {
    unpaired = 0
  }

  if (!is_fence) {
    line = defused(safe($0))

    if (is_item($0)) {
      in_list = 1
    } else if ($0 !~ /^[ \t]*$/ && !indent_of($0)) {
      in_list = 0
    }
  }

  level = 0

  if (!is_fence && match(line, /^ ? ? ?#+([ \t]|$)/)) {
    title = substr(line, RLENGTH + 1)
    hashes = substr(line, 1, RLENGTH)
    level = gsub(/#/, "", hashes)
    sub(/[ \t#]*$/, "", title)
  }

  lower = tolower(level ? title : line)

  if (level && indent_of($0) < 2 && lower ~ /^[^a-z]*breaking([ \t-]+changes?)?([ \t]*[:(].*)?$/) {
    state = "section"
    section_level = level
    blank = printed
    next
  }

  if (state == "section") {
    # An indented heading belongs to a list item and ends nothing.
    if (level && level <= section_level && indent_of($0) < 2) {
      state = ""
    } else if (level) {
      emit("**" title "**")
      next
    } else {
      emit(without_underline(line))
      next
    }
  }

  if (state == "paragraph") {
    # A fence that is already open belongs to the paragraph, whatever its lines look like.
    inside = is_fence && !opens_fence
    blank_line = !is_fence && line ~ /^[ \t]*$/
    ends = !is_fence && level && indent_of($0) < 2

    if (blank_line) {
      # A list item may hold more paragraphs; after "...:" comes a list or a code block.
      if (!after_blank && last ~ /:[ \t]*$/) {
        block = 1
      }

      after_blank = 1

      emit("")
      next
    } else if (!inside && !ends) {
      if (item && is_item($0) && indent_of($0) <= item_indent) {
        ends = 1
      } else if (after_blank && item && indent_of($0) <= item_indent) {
        ends = 1
      } else if (after_blank && !item && !block && !opens_fence) {
        ends = 1
      } else if (after_blank && !item && started && !is_item($0) && !indent_of($0) && !opens_fence) {
        # Past its first block, only lists, code and indented text continue the paragraph.
        ends = 1
      }
    }

    # Text after a blank line that is not a heading or another label was probably meant too.
    if (ends && after_blank && !level && !(item && is_item($0)) &&
        ($0 !~ /^[ \t]*\*\*[^*]*(:\*\*|\*\*:)/ ||
         tolower($0) ~ /^[ \t]*\*\*[^*]*(migrat|upgrad)/)) {
      print "truncated" > "/dev/stderr"
    }

    if (!ends) {
      if (!item && (is_item($0) || is_fence)) {
        block = 1
        started = 1
      } else if (after_blank) {
        started = 1
      }

      # A continuation line of a list item loses the indentation that the item gave it.
      if (!is_fence && item && indent_of(line) > item_indent) {
        line = dedent(line, item_indent + 2)
      }

      emit(without_underline(line))
      last = line
      after_blank = 0
      next
    }

    state = ""
  }

  footer = !is_fence && line ~ /^[ \t]*([-*+][ \t]+)?BREAKING[ -]CHANGE:/

  if (footer || (!is_fence && match(lower, /^[ \t]*([-*+][ \t]+)?\*\*breaking([ -]changes?)?(:\*\*|\*\*[ \t]*:)[ \t]*/))) {
    if (footer) {
      match(line, /^[ \t]*([-*+][ \t]+)?BREAKING[ -]CHANGE:[ \t]*/)
    }

    rest = defused(substr(line, RLENGTH + 1))
    item = is_item(line)
    item_indent = indent_of(line)
    state = "paragraph"
    block = (rest == "")
    started = 0
    after_blank = 0
    last = rest
    blank = printed
    emit(rest)
  }
}

END {
  if (mode == "extract" && state != "" && printed && fence != "") {
    print fence
  }
}
