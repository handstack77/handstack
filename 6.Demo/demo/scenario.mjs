const row = (values) => [{ type: 'Row', rows: [values] }];

export default async function ({ assert, check, call }) {
    const initialize = () => call('DMO', 'DMO000', 'ZD01', { inputs: row({ Dummy: '' }) });
    const findItems = async (itemType, keyword) => {
        const [items] = await call('DMO', 'DMO010', 'LD01', { inputs: row({ ItemType: itemType, Keyword: keyword }), outputs: ['Grid'] });
        return items;
    };

    await check('공통 테이블을 만들고 표본 기준정보를 등록한다', async () => {
        await initialize();
        const [state] = await call('DMO', 'DMO000', 'GD01', { inputs: row({ Dummy: '' }), outputs: ['Form'] });
        assert.equal(state.ReadyYN, 'Y');
    });

    await check('다시 초기화해도 품목이 중복되지 않는다', async () => {
        const before = await findItems('', '');
        await initialize();
        assert.equal((await findItems('', '')).length, before.length);
        assert.ok(before.length >= 8);
    });

    await check('품목을 유형으로 조회한다', async () => {
        const items = await findItems('FG', '');
        assert.ok(items.every((item) => item.ItemType === 'FG'));
        assert.ok(['FG-100', 'FG-200', 'FG-300'].every((itemCode) => items.some((item) => item.ItemCode === itemCode)));
    });

    await check('품목을 코드 또는 이름으로 찾는다', async () => {
        assert.deepEqual((await findItems('', 'RM-010')).map((item) => item.ItemCode), ['RM-010']);
        assert.ok((await findItems('', '게이트웨이')).some((item) => item.ItemCode === 'FG-300'));
    });

    await check('검색어는 SQL이 아니라 값으로 처리한다', async () => {
        assert.equal((await findItems('', "' OR 1=1 --")).length, 0);
    });

    await check('최근 업무 이벤트를 200건까지 조회한다', async () => {
        const [events] = await call('DMO', 'DMO000', 'LD01', { inputs: row({ Dummy: '' }), outputs: ['Grid'] });
        assert.ok(Array.isArray(events));
        assert.ok(events.length <= 200);
    });
}
