"""Audit lesson targets for independent BodyParts3D migration. Never remap by ID."""
from collections import defaultdict
import re
from check_atlas_lock import CUBE, manifest, verify
from hormone_lessons import lessons
from treatment_lessons import lessons as treatments


def canonical(name):
    """Expand explicit side suffixes only. Preserve anatomical qualifiers."""
    name = name.casefold().strip()
    match = re.fullmatch(r'(.+)\.([lr])', name)
    if match:
        return ('left ' if match[2] == 'l' else 'right ') + match[1]
    return name


def audit():
    path = 'bodyparts/parts.tsv'
    verify(CUBE / path, manifest()[path])
    index = defaultdict(list)
    for line in (CUBE / path).read_text().splitlines():
        _, _, fj, name = line.split('\t')
        index[canonical(name)].append(fj)

    targets = defaultdict(set)
    cues = []
    for group, library in [('Hormones', lessons), ('Treatments', treatments)]:
        for lesson, *_, steps in library:
            for _, target, _ in steps:
                terms = target.split('|')
                cues.append(terms)
                for term in terms:
                    targets[term].add(f'{group}/{lesson}')

    candidates = set()
    print('Target\tReview\tPossible DBCLS IDs\tLessons')
    for term in sorted(targets):
        names = index.get(canonical(term), [])
        if term.startswith('~'):
            status = 'pattern'
        elif len(names) == 1:
            status = 'unique label'
            candidates.add(term)
        else:
            status = 'duplicate' if names else 'manual review'
        print(term, status, ','.join(names) or '-', ', '.join(sorted(targets[term])), sep='\t')
    complete = sum(all(t in candidates for t in cue) for cue in cues)
    print(f'# {len(candidates)}/{len(targets)} targets have unique labels. '
          f'{complete}/{len(cues)} cues have only unique labels. No automatic transfers.')


if __name__ == '__main__':
    audit()
