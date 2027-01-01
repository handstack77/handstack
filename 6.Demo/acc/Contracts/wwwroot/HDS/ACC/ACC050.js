'use strict';
let $ACC050 = {
    prop: {
        statement: null,
        reports: {
            trial: {
                title: '합계잔액시산표',
                columns: [['AccountCode', '계정 코드'], ['AccountName', '계정과목'], ['OpeningBalance', '이월 잔액'], ['Debit', '당월 차변'], ['Credit', '당월 대변'], ['DebitBalance', '차변 잔액'], ['CreditBalance', '대변 잔액']]
            },
            income: {
                title: '손익계산서',
                columns: [['Title', '과목'], ['MonthAmount', '당월'], ['YearAmount', '당해 누계']]
            },
            balance: {
                title: '재무상태표',
                columns: [['Title', '과목'], ['Amount', '금액']]
            }
        }
    },

    hook: {
        pageLoad() {
            $acc.start(async () => {
                const [periods] = await $demo.call({ functionID: 'LD02', outputs: ['Grid'], noProgress: true }) || [];
                if (periods) {
                    const list = syn.$l.get('ddlPeriod');
                    list.replaceChildren(...periods.map((item) => new Option(`${item.Period} (${item.StatusName})`, item.Period)));
                    list.value = periods[Math.min(1, periods.length - 1)].Period;
                    list.addEventListener('change', () => $this.method.load());
                    syn.$l.get('ddlReport').addEventListener('change', () => $this.method.render());
                    $this.method.load();
                }
            });
        }
    },

    event: {
        btnPrint_click() {
            window.print();
        },

        btnExport_click() {
            if ($this.prop.statement == null) {
                return;
            }

            const { title, columns, rows } = $this.method.currentReport();
            const quote = (value) => `"${String(value ?? '').replaceAll('"', '""')}"`;
            const lines = [columns.map(([, text]) => quote(text)), ...rows.map((row) => columns.map(([name]) => quote(row[name])))];
            const blob = new Blob(['\ufeff' + lines.map((line) => line.join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' });
            syn.$l.blobToDownload(blob, `${title}_${$this.prop.statement.header.Period}.csv`);
        }
    },

    method: {
        async load() {
            const result = await $demo.call({ functionID: 'LD01', values: { Period: syn.$l.get('ddlPeriod').value }, outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            if (result) {
                const [header, trial, income, balance] = result;
                $this.prop.statement = { header, trial, income, balance };
                $this.method.render();
            }
        },

        currentReport() {
            const reportID = syn.$l.get('ddlReport').value;
            const report = $this.prop.reports[reportID];
            let rows = $this.prop.statement[reportID];
            if (reportID == 'trial') {
                const total = { RowType: 'GRAND', AccountCode: '', AccountName: '합계' };
                ['OpeningBalance', 'Debit', 'Credit', 'DebitBalance', 'CreditBalance'].forEach((name) => {
                    total[name] = rows.reduce((sum, row) => sum + row[name], 0);
                });
                rows = [...rows, total];
            }

            return { ...report, rows };
        },

        render() {
            if ($this.prop.statement == null) {
                return;
            }

            const { title, columns, rows } = $this.method.currentReport();
            const header = $this.prop.statement.header;
            const isNumber = (name) => ['AccountCode', 'AccountName', 'Title'].includes(name) == false;
            syn.$l.get('divReport').innerHTML = Mustache.render(syn.$l.get('tplReport').innerHTML, {
                title: title,
                period: header.Period,
                status: header.StatusName,
                createdAt: header.CreatedAt,
                headers: columns.map(([name, text]) => ({ text: text, align: isNumber(name) ? 'text-end' : '' })),
                rows: rows.map((row) => ({
                    rowClass: row.RowType == 'GRAND' ? 'acc-grand' : (row.RowType == 'TOTAL' ? 'acc-total' : ''),
                    cells: columns.map(([name]) => ({ text: isNumber(name) ? $demo.number(row[name]) : row[name], align: isNumber(name) ? 'text-end' : (name == 'Title' && row.RowType == 'ITEM' ? 'ps-4' : '') }))
                }))
            });
        }
    }
};
