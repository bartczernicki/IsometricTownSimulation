export function runPlaygroundChecks() {
    const check = (condition, message) => { if (!condition) throw new Error(message); };
    const bounds = maplewood.districtBounds();
    const school = bounds.find(item => item.id === 'school');
    const play = bounds.find(item => item.id === 'playground');
    const yard = bounds.find(item => item.id === 'play-yard');
    const memorial = bounds.find(item => item.id === 'memorial');
    check(school && play && yard && memorial, 'School, playground or memorial bounds are missing');
    check(play.minX >= 2.4 && play.maxX <= 6.4 && play.minZ > 71.7 && play.maxZ <= 79.1,
        'Playground geometry extends beyond the former hall lot or into the sidewalk');
    // The paved strips extend 3.5 + 2.2 units from the road centers at z=66 and x=20.
    check(memorial.minZ > 71.7 && memorial.maxZ < 73.1 - .32 && memorial.maxX < 14.3,
        'The memorial intrudes on the sidewalk or the approach to the catch lawn');
    check(yard.maxX < 14.3 && yard.minZ > memorial.maxZ, 'The lawn or fence crosses a sidewalk or memorial');
    const { catchX, catchZ } = maplewood.agents().layout.playground;
    check(catchX.every(x => x - .61 >= yard.minX && x + .61 <= yard.maxX) &&
        catchZ - .61 >= yard.minZ && catchZ + .61 <= yard.maxZ, 'A catch mark extends off the lawn');
    check(maplewood.project('school') && maplewood.project('hall') && maplewood.project('memorial'),
        'Stable school, hall or memorial story targets are missing');
    return { school, playground: play, yard, memorial, schoolTarget: maplewood.project('school'), playgroundTarget: maplewood.project('hall') };
}
