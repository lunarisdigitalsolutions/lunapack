"""Classify declared licenses without guessing at unfamiliar terms."""

from pathlib import Path
import re

from bom import read


ALLOWED, REVIEW, DENIED = range(3)
LABELS = {REVIEW: 'Needs review', DENIED: 'Non-compliant'}
IDENTIFIER = re.compile(r'[A-Za-z0-9.:-]+\+?')
MISSING = {'', 'UNKNOWN', 'UNKNOWN - SEE URL', 'NOASSERTION', 'NONE'}


def load_policy():
    policy = read(Path(__file__).with_name('license-policy.json'))
    return ({name.upper() for name in policy['allow']},
            {name.upper() for name in policy['denyFamilies']})


def expression_status(expression, policy):
    allowed, denied = policy
    # Splitting only at whitespace and parentheses leaves malformed tokens
    # intact so they cannot accidentally match an allowed license.
    tokens = iter(re.findall(r'[^\s()]+|[()]', expression.upper()))
    current = next(tokens, None)

    def take():
        nonlocal current
        token, current = current, next(tokens, None)
        return token

    def identifier():
        token = take()
        if token is None or token in ('AND', 'OR', 'WITH') or not IDENTIFIER.fullmatch(token):
            raise ValueError('Expected SPDX identifier')
        return token

    def atom():
        if current == '(':
            take()
            result = either()
            if take() != ')':
                raise ValueError('Unclosed SPDX group')
            return result
        token = identifier()
        result = DENIED if token.rstrip('+').split('-', 1)[0] in denied else REVIEW
        if token in allowed and result != DENIED:
            result = ALLOWED
        if current == 'WITH':
            take()
            identifier()
            result = max(REVIEW, result)
        return result

    def both():
        result = atom()
        while current == 'AND':
            take()
            result = max(result, atom())
        return result

    def either():
        result = both()
        while current == 'OR':
            take()
            result = min(result, both())
        return result

    try:
        result = either()
        return result if current is None else REVIEW
    except (ValueError, RecursionError):
        return REVIEW


def assess(declarations, policy):
    choices = sorted({value.strip() for value in declarations if isinstance(value, str)
                      and value.strip().upper() not in MISSING})
    if not choices:
        return REVIEW, 'Missing license evidence'
    statuses = [expression_status(value, policy) for value in choices]
    if len(choices) > 1:
        return (DENIED if all(status == DENIED for status in statuses) else REVIEW,
                'Multiple or conflicting declarations: ' + '; '.join(choices))
    return statuses[0], choices[0]


def cell(value):
    """Keep external metadata inside a Markdown table cell without mentions."""
    return ''.join(f'&#{ord(char)};' if char in '&<>|`@[]!*\\~' else char
                   for char in ' '.join(str(value).split()))


def license_table(rows):
    lines = ['| Dependency | Status | License evidence |', '| --- | --- | --- |']
    lines.extend(f'| {cell(name)} | {LABELS[status]} | {cell(evidence)} |'
                 for name, status, evidence in rows)
    return lines
