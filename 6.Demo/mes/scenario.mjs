import { execute } from '../demo-client.mjs';

const baseUrl = process.env.HANDSTACK_URL || 'http://localhost:8421';
const row = (values) => [{ type: 'Row', rows: [values] }];
const empty = row({ Dummy: '' });
const localDate = (days = 0) => {
    const date = new Date(Date.now() + days * 86400000);
    return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
};

export default async function ({ assert, check, call, callFail }) {
    const workflow = (transactionID, functionID, values) => ['MES', transactionID, functionID, { inputs: row(values), outputs: ['Form'], endpoint: 'workflow', commandType: 'W' }];
    const orders = async (status = '') => (await call('MES', 'MES020', 'LD02', { inputs: row({ Status: status }), outputs: ['Grid'] }))[0];
    const operations = async (workOrderNo) => (await call('MES', 'MES030', 'LD01', { inputs: row({ WorkDate: localDate() }), outputs: ['Grid'] }))[0].find((item) => item.WorkOrderNo === workOrderNo).Operations;
    const start = (workOrderNo, opSeq) => ['MES', 'MES030', 'UD01', { inputs: row({ WorkOrderNo: workOrderNo, OpSeq: opSeq }) }];
    const result = (workOrderNo, opSeq, goodQty, defectQty = 0, defectCode = '') => ['MES', 'MES030', 'MD01', {
        inputs: row({ WorkOrderNo: workOrderNo, OpSeq: opSeq, GoodQty: goodQty, DefectQty: defectQty, DefectCode: defectCode, WorkerName: '점검' }), outputs: ['Form']
    }];
    const suggest = (rule) => ['MES', 'MES020', 'GF01', { inputs: row({ Rule: rule }), outputs: ['Grid', 'Grid', 'Form'], commandType: 'F' }];
    const saveSchedule = (schedule) => ['MES', 'MES020', 'MD04', {
        inputs: row({ ScheduleJson: JSON.stringify(schedule.map(({ WorkOrderNo, OpSeq, EquipmentCode, PlanStart, PlanEnd }) => ({ WorkOrderNo, OpSeq, EquipmentCode, PlanStart, PlanEnd }))) }), outputs: ['Form']
    }];
    const api = (functionID, values, outputs) => ['MES', 'MES040', functionID, { inputs: row(values), outputs, commandType: 'A' }];

    await check('워크플로로 공통 기준정보와 MES 표본 데이터를 초기화한다', async () => {
        const [ready] = await call(...workflow('MES000', 'ZW01', { Reset: 'Y' }));
        assert.equal(ready.ReadyYN, 'Y');
    });

    await check('대시보드 거래 하나로 네 개의 결과를 조회한다', async () => {
        const data = await call('MES', 'MES000', 'LD01', { inputs: empty, outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
        assert.equal(data[0].OpenOrders, data[3].length);
        assert.equal(data[1].length, 14);
        assert.equal(data[2].length, 6);
    });

    await check('BOM을 여러 단계로 전개해 원자재 소요량을 더한다', async () => {
        const [tree, routing, materials] = await call('MES', 'MES010', 'GD01', { inputs: row({ ItemCode: 'FG-300', PlanQty: 10 }), outputs: ['Grid', 'Grid', 'Grid'] });
        assert.ok(tree.some((item) => item.LevelNo === 2));
        assert.equal(routing.length, 4);
        const leafQty = (itemCode) => tree.filter((item) => item.ItemCode === itemCode).reduce((sum, item) => sum + item.RequiredQty, 0);
        assert.ok(materials.length > 0);
        for (const material of materials) {
            assert.equal(material.RequiredQty, leafQty(material.ItemCode));
        }
    });

    await check('ERP 이벤트를 두 번 가져와도 생산 요청이 중복되지 않는다', async () => {
        const importEvents = async () => (await call('MES', 'MES020', 'MD01', { inputs: empty, outputs: ['Form'] }))[0].OpenCount;
        assert.equal(await importEvents(), await importEvents());
    });

    await check('선택한 생산 요청만 작업지시로 만들고, 취소하면 요청을 되살린다', async () => {
        const demands = async () => (await call('MES', 'MES020', 'LD01', { inputs: empty, outputs: ['Grid'] }))[0];
        const before = await demands();
        await call('MES', 'MES020', 'MD02', { inputs: [{ type: 'List', rows: before.map((item, index) => ({ SelectYN: index === 0 ? 1 : 0, DemandID: item.DemandID })) }] });
        assert.equal((await demands()).length, before.length - 1);
        const [created] = await orders('PLANNED');
        assert.equal(created.Remark, before[0].DocNo);
        await call('MES', 'MES020', 'UD01', { inputs: row({ WorkOrderNo: created.WorkOrderNo }) });
        assert.equal((await demands()).length, before.length);
    });

    let created;
    await check('작업지시를 직접 등록하고 잘못된 품목과 수량을 거부한다', async () => {
        const order = { ItemCode: 'FG-100', PlanQty: 20, DueDate: localDate(7), Priority: 2, Remark: '점검' };
        [created] = await call('MES', 'MES020', 'MD03', { inputs: row(order), outputs: ['Form'] });
        assert.match(created.WorkOrderNo, /^WO\d{8}-\d{3}$/);
        await callFail('공정 순서가 없는 품목', 'MES', 'MES020', 'MD03', { inputs: row({ ...order, ItemCode: 'RM-010' }), outputs: ['Form'] });
        await callFail('CHECK constraint failed', 'MES', 'MES020', 'MD03', { inputs: row({ ...order, PlanQty: 0 }), outputs: ['Form'] });
    });

    await check('Node.js 함수가 설비와 근무 시간이 겹치지 않는 일정을 제안한다', async () => {
        const [schedule, , summary] = await call(...suggest('DUE'));
        assert.equal(schedule.length, summary.ScheduleCount);
        for (const item of schedule) {
            assert.ok(item.PlanStart.slice(11) >= '09:00' && item.PlanEnd.slice(11) <= '18:00');
            assert.equal(schedule.filter((other) => other !== item && other.EquipmentCode === item.EquipmentCode && other.PlanStart < item.PlanEnd && other.PlanEnd > item.PlanStart).length, 0);
        }
        await callFail('일정 규칙', ...suggest('UNKNOWN'));
    });

    await check('제안한 일정을 저장해 작업지시를 확정하고, 겹치는 일정은 모두 되돌린다', async () => {
        const [schedule] = await call(...suggest('PRIORITY'));
        await call(...saveSchedule(schedule));
        assert.equal((await orders('PLANNED')).length, 0);
        const saved = (await orders()).find((item) => item.WorkOrderNo === created.WorkOrderNo);
        assert.equal(saved.Status, 'RELEASED');
        const overlapped = schedule.map((item) => ({ ...item, PlanStart: `${localDate(3)} 09:00`, PlanEnd: `${localDate(3)} 10:00` }));
        await callFail('겹치는 작업', ...saveSchedule(overlapped));
        assert.equal((await orders()).find((item) => item.WorkOrderNo === created.WorkOrderNo).PlanEnd, saved.PlanEnd);
    });

    const running = `WO${localDate().replaceAll('-', '')}-001`;
    await check('작업지시 안에 공정을 담아 조회한다', async () => {
        const list = await operations(running);
        assert.deepEqual(list.map((item) => item.OpSeq), [10, 20, 30]);
        assert.equal(list[0].Status, 'RUN');
    });

    await check('앞 공정, 남은 수량, 완료 조건을 지키지 않으면 거부한다', async () => {
        await callFail('앞 공정이 끝나야', ...start(running, 20));
        await callFail('남은 수량보다', ...result(running, 10, 41));
        await callFail('끝나지 않은 공정', ...workflow('MES030', 'UW01', { WorkOrderNo: running }));
        await callFail('작업지시를 찾을 수 없습니다', ...workflow('MES030', 'UW01', { WorkOrderNo: 'NONE' }));
    });

    await check('실적을 나누어 등록하면 양품만 다음 공정으로 넘어가고 완료 워크플로가 끝난다', async () => {
        const [partial] = await call(...result(running, 10, 25));
        assert.deepEqual([partial.OperationStatus, partial.RemainQty], ['RUN', 15]);
        const [finished] = await call(...result(running, 10, 14, 1, 'ASSEMBLY'));
        assert.equal(finished.OperationStatus, 'DONE');
        assert.equal((await operations(running))[1].InputQty, 39);
        for (const opSeq of [20, 30]) {
            await call(...start(running, opSeq));
            await call(...result(running, opSeq, 39));
        }
        const [completed] = await call(...workflow('MES030', 'UW01', { WorkOrderNo: running }));
        assert.deepEqual([completed.Status, completed.GoodQty, completed.DefectQty], ['COMPLETED', 39, 1]);
        await callFail('진행 중인 작업지시만', ...workflow('MES030', 'UW01', { WorkOrderNo: running }));
    });

    await check('공정 목록과 필터로 이력을 검색하고 작업지시를 추적한다', async () => {
        const search = async (processCodes, filters = [], defectYN = '') => (await call('MES', 'MES060', 'LD02', {
            inputs: row({ DefectYN: defectYN, ProcessCodes: processCodes, Filters: JSON.stringify(filters) }), outputs: ['Grid']
        }))[0];
        assert.ok((await search('SMT,ASM')).every((item) => ['표면 실장', '조립'].includes(item.ProcessName)));
        assert.equal((await search('SMT,ASM,TST,PKG', [{ groupID: 'WorkOrderNo', logic: 'AND', operator: 'eq', key: running }])).length, 4);
        assert.ok((await search('ASM', [], 'Y')).every((item) => item.DefectQty > 0));
        assert.equal((await search("SMT') OR 1=1 --")).length, 0);
        const [order, history] = await call('MES', 'MES060', 'GD01', { inputs: row({ WorkOrderNo: running }), outputs: ['Form', 'Grid'] });
        assert.equal(order.StatusName, '완료');
        assert.ok(history.length >= 8);
    });

    await check('측정값을 추가하고 Python 함수로 관리도를 계산한다', async () => {
        const values = { CheckItemCode: 'TORQUE', Value1: 0.5, Value2: 0.51, Value3: 0.49, Value4: 0.5, Value5: 0.5 };
        const [saved] = await call('MES', 'MES050', 'MD01', { inputs: row(values), outputs: ['Form'] });
        const analysis = await execute('MES', 'MES050', 'GF01', { inputs: row({ CheckItemCode: 'TORQUE' }), outputs: ['Grid', 'Form'], commandType: 'F' });
        if (analysis.ok === false) {
            console.log('    Python을 켜지 않아 관리도 계산 점검을 건너뜁니다. 6.Demo/mes/README.md의 Python 설정을 확인하세요');
            return;
        }
        assert.equal(analysis.data[0].length, saved.LastGroupNo);
        assert.ok(analysis.data[1].Cpk > 0);
    });

    await check('설비 API 서버를 시작하고 명령, 수집, 저장을 이어서 실행한다', async () => {
        const [before] = await call(...api('GA01', { Dummy: '' }, ['Form']));
        if (before.Status !== 'Running') {
            await callFail('서버가 실행 중인지 확인하세요', ...workflow('MES040', 'MW01', { Dummy: '' }));
            const [started] = await call(...api('UA02', { Dummy: '' }, ['Form']));
            assert.ok(started.Success, started.Message);
        }

        const command = (name, equipmentCode = 'PKG-01') => api('UA01', { EquipmentCode: equipmentCode, Command: name }, ['Form']);
        const collect = async () => {
            const [saved] = await call(...workflow('MES040', 'MW01', { Dummy: '' }));
            assert.equal(saved.SavedCount, 6);
            const [equipments, downtimes] = await call('MES', 'MES040', 'LD01', { inputs: empty, outputs: ['Grid', 'Grid'] });
            return { status: equipments.find((item) => item.EquipmentCode === 'PKG-01').Status, downtime: downtimes.find((item) => item.EquipmentCode === 'PKG-01') };
        };

        await call(...command('reset'));
        await call(...command('alarm'));
        await callFail('알람을 먼저 해제', ...command('start'));
        await callFail('찾을 수 없습니다', ...command('start', 'NONE'));
        const alarm = await collect();
        assert.equal(alarm.status, 'ALARM');
        assert.equal(alarm.downtime.EndedAt, '진행 중');

        await call(...command('reset'));
        await new Promise((resolve) => setTimeout(resolve, 1100));
        const normal = await collect();
        assert.equal(normal.status, 'IDLE');
        assert.notEqual(normal.downtime.EndedAt, '진행 중');

        if (before.Status !== 'Running') {
            await call(...api('UA03', { Dummy: '' }, ['Form']));
        }
    });

    await check('거래 로그에서 방금 거부된 거래를 찾는다', async () => {
        await new Promise((resolve) => setTimeout(resolve, 1500));
        const query = new URLSearchParams({ applicationID: 'HDS', projectID: 'MES', transactionID: 'MES030', serviceID: 'UW01', startedAt: `${localDate()} 00:00:00`, endedAt: `${localDate()} 23:59:59` });
        const response = await fetch(`${baseUrl}/logger/api/log/list?${query}`);
        assert.equal(response.status, 200);
        const logs = await response.json();
        assert.ok(logs.length > 0);
    });
}
