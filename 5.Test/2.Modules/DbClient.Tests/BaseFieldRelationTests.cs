using System.Collections.Generic;
using System.Data;
using System.Linq;

using dbclient.DataClient;

using HandStack.Web.MessageContract.DataObject;

using Xunit;

namespace DbClient.Tests
{
    public class BaseFieldRelationTests
    {
        private static DataSet CreateParentChildSet()
        {
            var ds = new DataSet();

            var parents = new DataTable();
            parents.Columns.Add("Id", typeof(string));
            parents.Rows.Add("1");
            parents.Rows.Add("O'Brien");
            ds.Tables.Add(parents);

            var children = new DataTable();
            children.Columns.Add("ParentId", typeof(string));
            children.Columns.Add("Name", typeof(string));
            children.Rows.Add("1", "a");
            children.Rows.Add("1", "b");
            children.Rows.Add("O'Brien", "c");
            ds.Tables.Add(children);

            return ds;
        }

        private static BaseFieldRelation Relation(int baseSequence, bool disposeResult, params (string BaseFieldID, string ChildrenFieldID)[] mappings)
        {
            return new BaseFieldRelation
            {
                RelationFieldID = "Children",
                BaseSequence = baseSequence,
                DisposeResult = disposeResult,
                RelationMappings = mappings.Select(item => new RelationMapping { BaseFieldID = item.BaseFieldID, ChildrenFieldID = item.ChildrenFieldID }).ToList()
            };
        }

        [Fact]
        public void ChildrenAreMatchedByChildColumnAndBaseRowKey()
        {
            using var ds = CreateParentChildSet();

            QueryDataClient.ApplyBaseFieldRelations(ds, [null, Relation(0, false, ("ParentId", "Id"))]);

            var first = (DataTable)ds.Tables[0].Rows[0]["Children"];
            Assert.Equal(["a", "b"], first.Rows.Cast<DataRow>().Select(row => row.Field<string>("Name")).ToArray());
            Assert.False(first.Columns.Contains("ParentId"));
        }

        [Fact]
        public void ValueWithSingleQuoteDoesNotBreakTheRowFilter()
        {
            using var ds = CreateParentChildSet();

            QueryDataClient.ApplyBaseFieldRelations(ds, [null, Relation(0, false, ("ParentId", "Id"))]);

            var second = (DataTable)ds.Tables[0].Rows[1]["Children"];
            Assert.Equal(["c"], second.Rows.Cast<DataRow>().Select(row => row.Field<string>("Name")).ToArray());
        }

        [Fact]
        public void ColumnNameWithSpecialCharactersIsEscaped()
        {
            using var ds = new DataSet();
            var parents = new DataTable();
            parents.Columns.Add("Id", typeof(string));
            parents.Rows.Add("1");
            ds.Tables.Add(parents);
            var children = new DataTable();
            children.Columns.Add("Parent]Id", typeof(string));
            children.Columns.Add("Name", typeof(string));
            children.Rows.Add("1", "a");
            ds.Tables.Add(children);

            QueryDataClient.ApplyBaseFieldRelations(ds, [null, Relation(0, false, ("Parent]Id", "Id"))]);

            Assert.Single(((DataTable)ds.Tables[0].Rows[0]["Children"]).Rows);
        }

        [Fact]
        public void MappingColumnsMissingFromTheirTablesAreSkippedWithoutError()
        {
            using var ds = CreateParentChildSet();

            QueryDataClient.ApplyBaseFieldRelations(ds, [null, Relation(0, false, ("Missing", "Id"))]);

            Assert.True(ds.Tables[0].Columns.Contains("Children"));
            Assert.True(ds.Tables[0].Rows[0].IsNull("Children"));
        }

        [Fact]
        public void SelfReferencingTreeKeepsChildOwnIdAndDropsParentPointer()
        {
            using var ds = new DataSet();
            var menus = new DataTable();
            menus.Columns.Add("MenuID", typeof(string));
            menus.Columns.Add("ParentMenuID", typeof(string));
            menus.Rows.Add("root", "");
            menus.Rows.Add("child", "root");
            ds.Tables.Add(menus);

            QueryDataClient.ApplyBaseFieldRelations(ds, [Relation(0, false, ("ParentMenuID", "MenuID"))]);

            var children = (DataTable)ds.Tables[0].Rows[0]["Children"];
            Assert.Single(children.Rows);
            Assert.Equal("child", children.Rows[0]["MenuID"]);
            Assert.False(children.Columns.Contains("ParentMenuID"));
        }

        [Fact]
        public void EveryDisposeResultTableIsRemovedEvenWhenAdjacent()
        {
            using var ds = CreateParentChildSet();
            var extra = new DataTable();
            extra.Columns.Add("ParentId", typeof(string));
            extra.Rows.Add("1");
            ds.Tables.Add(extra);

            QueryDataClient.ApplyBaseFieldRelations(ds, [null, Relation(0, true, ("ParentId", "Id")), Relation(0, true, ("ParentId", "Id"))]);

            Assert.Single(ds.Tables);
        }

        [Fact]
        public void FewerRelationsThanTablesDoesNotThrow()
        {
            using var ds = CreateParentChildSet();

            QueryDataClient.ApplyBaseFieldRelations(ds, [null]);

            Assert.Equal(2, ds.Tables.Count);
        }
    }
}
