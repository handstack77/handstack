const row = (values) => [{ type: 'Row', rows: [values] }];
const localDate = (date = new Date()) => `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
const monthOf = (months) => {
    const today = new Date();
    return localDate(new Date(today.getFullYear(), today.getMonth() + months, 1)).slice(0, 7);
};

export default async function ({ assert, check, call, callFail }) {
    const lastMonth = monthOf(-1);
    const grid = async (transactionID, functionID, values) => (await call('ACC', transactionID, functionID, { inputs: row(values), outputs: ['Grid'] }))[0];
    const actor = (actorID, values) => ({ ActorID: actorID, '#UserID': '', ...values });
    const workflow = (transactionID, functionID, actorID, values) => ['ACC', transactionID, functionID, { inputs: row(actor(actorID, values)), outputs: ['Form'], endpoint: 'workflow', commandType: 'W' }];
    const close = (actorID, period, closeKey) => ['ACC', 'ACC040', 'US01', { inputs: row(actor(actorID, { Period: period, CloseKey: closeKey })), outputs: ['Form'], commandType: 'S' }];
    const saveRequest = (header, lines) => ['ACC', 'ACC021', 'MD01', {
        inputs: [
            { type: 'Row', rows: [{ JournalNo: '', JournalDate: localDate(), Description: '시험 전표', ...header }] },
            { type: 'List', rows: lines.map((line, index) => ({ Flag: 'C', JournalNo: header.JournalNo || '', LineNo: index + 1, PartnerCode: '', Debit: 0, Credit: 0, Remark: '', ...line })) },
            { type: 'Row', rows: [{ JournalNo: header.JournalNo || '' }] }
        ],
        outputs: ['Form']
    }];
    const save = async (header, lines) => (await call(...saveRequest(header, lines)))[0];
    const approve = async (journalNo, requester = 'acc-staff') => {
        await call(...workflow('ACC020', 'UW01', requester, { JournalNo: journalNo }));
        return (await call(...workflow('ACC020', 'UW02', 'acc-manager', { JournalNo: journalNo })))[0];
    };
    const journals = (status) => grid('ACC020', 'LD01', { StartDate: `${monthOf(-5)}-01`, EndDate: `${monthOf(1)}-28`, Status: status, Keyword: '' });
    const findPeriod = async (period) => (await grid('ACC040', 'LD01', { Dummy: '' })).find((item) => item.Period === period);
    const expense = [{ AccountCode: '8110', Debit: 30000 }, { AccountCode: '1020', Credit: 30000 }];

    await check('워크플로로 공통 기준정보와 회계 표본 데이터를 초기화한다', async () => {
        const [ready] = await call('ACC', 'ACC000', 'ZW01', { inputs: row({ Reset: 'Y' }), outputs: ['Form'], endpoint: 'workflow', commandType: 'W' });
        assert.equal(ready.ReadyYN, 'Y');
        const [summary, pending, months] = await call('ACC', 'ACC000', 'LD01', { inputs: row({ Dummy: '' }), outputs: ['Form', 'Grid', 'Grid'] });
        assert.equal(summary.OpenPeriod, lastMonth);
        assert.equal(summary.RequestedCount, pending.length);
        assert.equal(months.length, 6);
    });

    await check('계정과목을 등록, 수정, 삭제하고 전표에 쓴 계정은 사용 중지한다', async () => {
        const account = { AccountCode: '8990', AccountName: '시험비용', AccountType: 'EXPENSE', StatementGroup: 'SGA', PartnerYN: 'N', UseYN: 'Y' };
        const change = (rows) => call('ACC', 'ACC010', 'MD01', { inputs: [{ type: 'List', rows }] });
        const find = async (code) => (await grid('ACC010', 'LD01', { Keyword: code, AccountType: '', UseYN: '' }))[0];
        await change([{ Flag: 'C', ...account }]);
        await change([{ Flag: 'U', ...account, AccountName: '시험비용 수정' }]);
        assert.equal((await find('8990')).AccountName, '시험비용 수정');
        await change([{ Flag: 'D', ...account }]);
        assert.equal(await find('8990'), undefined);
        const used = await find('1020');
        await change([{ Flag: 'D', ...used }]);
        assert.equal((await find('1020')).UseYN, 'N');
        await callFail('사용 중인 계정과목', ...saveRequest({}, expense));
        await change([{ Flag: 'U', ...used }]);
        assert.equal((await find('1020')).UseYN, 'Y');
    });

    let journal;
    await check('전표 번호를 매기고 분개 합계를 서버에서 계산한다', async () => {
        journal = await save({}, expense);
        assert.match(journal.JournalNo, /^JV\d{8}-\d{3}$/);
        assert.equal(journal.DebitTotal, 30000);
        assert.equal(journal.CreditTotal, 30000);
        const changed = await save({ JournalNo: journal.JournalNo, Description: '분개 나누기' }, [
            { Flag: 'U', AccountCode: '8110', Debit: 20000 }, { Flag: 'U', AccountCode: '1020', Credit: 30000 }, { AccountCode: '8120', Debit: 10000 }
        ]);
        assert.equal(changed.JournalNo, journal.JournalNo);
        assert.equal(changed.DebitTotal, 30000);
    });

    await check('잘못된 분개가 있으면 전표 머리글까지 저장하지 않는다', async () => {
        const before = (await journals('')).length;
        await callFail('CHECK constraint failed', ...saveRequest({}, [{ AccountCode: '8110', Debit: 1000, Credit: 1000 }]));
        await callFail('거래처를 입력하세요', ...saveRequest({}, [{ AccountCode: '1080', Debit: 1000 }]));
        await callFail('전표를 등록할 수 없습니다', ...saveRequest({ JournalDate: `${monthOf(-2)}-15` }, expense));
        assert.equal((await journals('')).length, before);
    });

    await check('차변과 대변이 다르면 승인을 요청할 수 없다', async () => {
        const unbalanced = await save({}, [{ AccountCode: '8110', Debit: 1000 }, { AccountCode: '1020', Credit: 900 }]);
        await callFail('차변과 대변', ...workflow('ACC020', 'UW01', 'acc-staff', { JournalNo: unbalanced.JournalNo }));
        await call('ACC', 'ACC020', 'DD01', { inputs: row({ JournalNo: unbalanced.JournalNo }) });
        assert.equal((await journals('')).some((item) => item.JournalNo === unbalanced.JournalNo), false);
    });

    await check('팀장만, 그리고 요청자가 아닌 사람만 승인할 수 있다', async () => {
        const { JournalNo } = journal;
        await call(...workflow('ACC020', 'UW01', 'acc-staff', { JournalNo }));
        await callFail('회계 팀장만 승인', ...workflow('ACC020', 'UW02', 'acc-clerk', { JournalNo }));
        await callFail('작성 중이거나 반려된 전표만', ...saveRequest({ JournalNo }, expense));
        await call(...workflow('ACC020', 'UW03', 'acc-manager', { JournalNo, RejectReason: '증빙 누락' }));
        const [rejected] = (await journals('REJECTED')).filter((item) => item.JournalNo === JournalNo);
        assert.equal(rejected.RejectReason, '증빙 누락');
        await call(...workflow('ACC020', 'UW01', 'acc-manager', { JournalNo }));
        await callFail('승인을 요청한 사람', ...workflow('ACC020', 'UW02', 'acc-manager', { JournalNo }));
        await callFail('승인을 요청한 사람', 'ACC', 'ACC020', 'UD02', { inputs: row({ JournalNo, ActorID: 'acc-manager' }) });
        await call(...workflow('ACC020', 'UW02', 'acc-director', { JournalNo }));
        await callFail('수정하거나 삭제할 수 있습니다', 'ACC', 'ACC020', 'DD01', { inputs: row({ JournalNo }) });
        const [, history] = await call('ACC', 'ACC020', 'LD02', { inputs: row({ JournalNo }), outputs: ['Grid', 'Grid'] });
        assert.ok(history.length >= 4);
    });

    await check('승인한 전표는 역분개 전표 하나로만 바로잡는다', async () => {
        const reverse = async () => (await call('ACC', 'ACC020', 'MD01', { inputs: row({ JournalNo: journal.JournalNo }), outputs: ['Form'] }))[0].ReversalNo;
        const reversalNo = await reverse();
        assert.equal(await reverse(), reversalNo);
        const [lines] = await call('ACC', 'ACC020', 'LD02', { inputs: row({ JournalNo: reversalNo }), outputs: ['Grid', 'Grid'] });
        assert.equal(lines.find((line) => line.AccountCode === '1020').Debit, 30000);
        assert.equal((await approve(reversalNo)).Status, 'POSTED');
    });

    await check('승인한 전표마다 JOURNAL_POSTED 이벤트를 하나 남긴다', async () => {
        const events = await call('DMO', 'DMO000', 'LD01', { inputs: row({ Dummy: '' }), outputs: ['Grid'] });
        const posted = events[0].filter((event) => event.EventType === 'JOURNAL_POSTED' && event.DocNo === journal.JournalNo);
        assert.equal(posted.length, 1);
        assert.equal(posted[0].SupplyAmount, 30000);
    });

    await check('마감 전 점검에 실패하면 이유를 모두 알리고 기간을 다시 연다', async () => {
        const request = close('acc-manager', lastMonth, `fail-${Date.now()}`);
        await callFail('규칙 위반', ...request);
        const period = await findPeriod(lastMonth);
        assert.equal(period.Status, 'OPEN');
        assert.ok(period.UnpostedCount > 0);
        const history = await grid('ACC040', 'LD02', { Period: lastMonth });
        assert.equal(history[0].ActionName, '마감 중단');
        await callFail('규칙 위반', ...close('acc-staff', lastMonth, `staff-${Date.now()}`));
        assert.equal((await findPeriod(lastMonth)).Status, 'OPEN');
    });

    await check('업무 이벤트를 전표로 만들고 같은 문서는 다시 만들지 않는다', async () => {
        const list = () => grid('ACC030', 'LD01', { Dummy: '' });
        const [event] = await list();
        if (event) {
            const preview = await grid('ACC030', 'LD02', { EventType: event.EventType, DocNo: event.DocNo, EventDate: event.EventDate });
            assert.equal(preview.reduce((sum, line) => sum + line.Debit, 0), event.Amount);
            assert.equal(preview.reduce((sum, line) => sum + line.Credit, 0), event.Amount);
            const count = (await journals('DRAFT')).length;
            const create = () => call('ACC', 'ACC030', 'MD01', { inputs: [{ type: 'List', rows: [{ SelectYN: '1', EventType: event.EventType, DocNo: event.DocNo, EventDate: event.EventDate }] }] });
            await create();
            await create();
            assert.equal((await journals('DRAFT')).length, count + 1);
            assert.equal((await list()).some((item) => item.DocNo === event.DocNo && item.EventType === event.EventType), false);
        }
        else {
            console.log('    ERP 이벤트가 없어 전표 만들기는 건너뜁니다. ERP 시나리오를 먼저 실행하세요');
        }
    });

    await check('수금 전표를 한 번만 만들고 잔액을 넘으면 거부한다', async () => {
        const find = async () => (await grid('ACC060', 'LD01', { PartnerType: 'C', Keyword: '' })).find((item) => item.AvailableAmount > 1000);
        const partner = await find();
        const paymentKey = `pay-${Date.now()}`;
        const pay = (amount, key) => ['ACC', 'ACC060', 'MD01', { inputs: row({ PartnerCode: partner.PartnerCode, PaymentDate: localDate(), Amount: amount, PaymentKey: key }), outputs: ['Form'] }];
        const [first] = await call(...pay(1000, paymentKey));
        const [second] = await call(...pay(1000, paymentKey));
        assert.equal(second.JournalNo, first.JournalNo);
        await callFail('', ...pay(partner.AvailableAmount, `${paymentKey}-over`));
        assert.equal((await approve(first.JournalNo)).Status, 'POSTED');
    });

    await check('점검을 통과하면 잔액을 저장하고 마감하며, 마감한 달은 바꿀 수 없다', async () => {
        const events = (await grid('ACC030', 'LD01', { Dummy: '' })).filter((item) => item.JournalDate.startsWith(lastMonth));
        if (events.length > 0) {
            await call('ACC', 'ACC030', 'MD01', { inputs: [{ type: 'List', rows: events.map(({ EventType, DocNo, EventDate }) => ({ SelectYN: '1', EventType, DocNo, EventDate })) }] });
        }

        const unposted = (await journals('')).filter((item) => item.JournalDate.startsWith(lastMonth) && item.Status !== 'POSTED');
        for (const item of unposted) {
            if (item.Status === 'REQUESTED') {
                await call(...workflow('ACC020', 'UW02', 'acc-manager', { JournalNo: item.JournalNo }));
            }
            else {
                await approve(item.JournalNo);
            }
        }

        const [closed] = await call(...close('acc-manager', lastMonth, `close-${Date.now()}`));
        assert.equal(closed.Status, 'CLOSED');
        await callFail('규칙 위반', ...close('acc-manager', lastMonth, `again-${Date.now()}`));
        assert.equal((await findPeriod(lastMonth)).Status, 'CLOSED');
        await callFail('전표를 등록할 수 없습니다', ...saveRequest({ JournalDate: `${lastMonth}-15` }, expense));
    });

    await check('시산표의 차변과 대변, 재무상태표의 자산과 부채·자본이 같다', async () => {
        for (const period of [lastMonth, monthOf(0)]) {
            const [header, trial, income, balance] = await call('ACC', 'ACC050', 'LD01', { inputs: row({ Period: period }), outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            const sum = (name) => trial.reduce((total, item) => total + item[name], 0);
            assert.equal(sum('Debit'), sum('Credit'));
            assert.equal(sum('DebitBalance'), sum('CreditBalance'));
            assert.equal(header.AssetTotal, header.FundingTotal);
            assert.ok(income.length > 0 && balance.length > 0);
        }
    });

    await check('팀장이 사유를 남기고 마지막 마감만 취소할 수 있다', async () => {
        await callFail('회계 팀장만 마감', ...workflow('ACC040', 'UW01', 'acc-staff', { Period: lastMonth, Reason: '시험' }));
        await callFail('도입 전 기간의 마감은', ...workflow('ACC040', 'UW01', 'acc-manager', { Period: monthOf(-2), Reason: '시험' }));
        await call(...workflow('ACC040', 'UW01', 'acc-manager', { Period: lastMonth, Reason: '비용 전표 추가' }));
        assert.equal((await findPeriod(lastMonth)).Status, 'OPEN');
    });
}
