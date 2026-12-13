export function runPlaygroundChecks() {
    const check = (condition, message) => { if (!condition) throw new Error(message); };
    const bounds = maplewood.districtBounds();
    const school = bounds.find(item => item.id === 'school');
    const play = bounds.find(item => item.id === 'playground');
    check(school && play, 'School and playground bounds are missing');
    check(play.minX >= 2.4 && play.maxX <= 6.4 && play.minZ >= 71.5 && play.maxZ <= 79.1,
        'Playground geometry extends beyond the former hall lot or into the sidewalk');
    check(maplewood.project('school') && maplewood.project('hall'),
        'Stable school and hall story targets are missing');
    return { school, playground: play, schoolTarget: maplewood.project('school'), playgroundTarget: maplewood.project('hall') };
}
