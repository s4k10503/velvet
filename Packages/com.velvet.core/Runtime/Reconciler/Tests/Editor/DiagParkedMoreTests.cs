#nullable enable
using System.Collections.Generic;
using NUnit.Framework;

namespace Velvet.Tests
{
    internal sealed class DiagParkedMoreTests : Velvet.TestUtilities.PanelTestBase
    {
        [Test]
        public void Compare([Values(0, 1)] int own)
        {
            var rows = (own == 0 ? R0 : R1).Trim().Split('\n');
            var bad = new List<string>();
            foreach (var row in rows)
            {
                var at = row.Split('|');
                string got;
                try { got = ParkedPassSharedTargetTests.Play(at[0], own == 1, _window.rootVisualElement); }
                catch (System.Exception thrown) { got = "THROWS " + thrown.GetType().Name + " " + thrown.Message + " " + thrown.StackTrace?.Split('\n')[0]; }
                if (at[0].Contains("/")) got = System.Text.RegularExpressions.Regex.Replace(got, " made again: \\w+", "");
                if (System.Text.RegularExpressions.Regex.IsMatch(at[0], "(^| )([a-ep-t]>|[a-ep-t]@)")) continue;
                if (got != at[1].Trim()) bad.Add(at[0] + "\n   R " + at[1].Trim() + "\n   V " + got);
            }
            bad.Sort((x, y) => x.Length - y.Length);
            Assert.That(string.Join("\n", bad.GetRange(0, System.Math.Min(60, bad.Count))) + (bad.Count == 0 ? "" : "\n" + bad.Count + " of " + rows.Length + " differ"), Is.Empty);
        }

        private const string R0 = @"B=pqrst B! A=acd/e A=abc/d A! B~|pqrst,pqrstabcd,abcd
B=rtqs B! B=rqtp A=b/d A! n@2 q> t> A=ba/ec n@- B! A!|rtqs,rtqsbd,rtnqsbd,rtnsbd,rnsbd,rsbd,rbdtp,rbtpaec
A?ebd A! m@5 n@6 A~ B=rp/t B! n@- B~|_,m,mn,mn,mnrpt,mrpt,m
A=bc A! B%rpt A=abcde A! A=ace A! B!|bc,abcde,ace,acerpt
A=ed A! A=ace A! B=rp A=bcdea m@- n@- m@3 B! A=aec m@8 A!|ed,ace,ace,ace,acem,acemrp,acerpm,aerpmc
A=abcde A! B%pqt A~ B! B%spr B!|abcde,_,pqt,spr
A=bce A! A=adbc n@- A! m@- A?abc B=pqr/s B=_/rtqp B! A!|bce,bce,adbc,adbc,adbcrtqp,rtqp
A%abcde A! n@4 A%acde B=rpqt A%aceb n@4 A! n@1 A%abcde A! B!|abcde,abcdne,abcdne,acebn,anceb,anbcde,anbcderpqt
A=abcd A! m@- B=qst m@8 A=- m@0 B! A!|abcd,abcd,abcdm,mabcd,mabcdqst,mqst
A=cde A! A=cdb A! m@0 m@2 B=qrst A=ac B=pqrst B! n@- A!|cde,cdb,mcdb,cdmb,cdmbpqrst,cdmbpqrst,acmpqrst
B%tqsp B! A%ade B%qrt B~ m@- A! A%bac d> e> A%dae A!|tqsp,_,_,ade,ae,a,d
A=e/abc A! B=pr n@2 A=a/bcde B! m@- B~ A!|eabc,eanbc,eanbcpr,eanbcpr,eanbc,nbcade
A=e/_ A! n@1 B=rqps B! m@1 A~ B=pqrst B!|e,en,enrqps,emnrqps,mnrqps,mnpqrst
B=prt/_ B! A%abde B=p/qrt m@4 A! B!|prt,prtm,prtmabde,pmabdeqrt
B=_/stqp B! B=_/qps n@8 A=b/d m@3 B! A!|stqp,stqpn,stqmpn,qmpns,qmpnsbd
B=tps B! A%ce B=stpr n@8 m@4 A! B!|tps,tpsn,tpsnm,tpsnmce,snmcetpr
B%prt B! B%pst B~ n@3|prt,_,n
A%cde A! m@- m@2 A%ebcd A! B%pqst A~ n@7 B! m@2|cde,cde,cdme,ebmcd,m,mn,mnpqst,npmqst
B=pqt B! m@0 m@2 A%ced A! n@- B=pt m@- n@- B=pqr q> B!|pqt,mpqt,pqmt,pqmtced,pqmtced,pqtced,pqtced,ptced,pcedr
B?qrp B! n@1 B=- B~ A=ce A!|_,n,n,nce
A=aebc A! A~ m@- B=trps B!|aebc,_,_,trps
A=abcde A! n@2 A=- A=cde m@4 A!|abcde,abncde,abncmde,ncmde
A=bcde A! A=abcd B?pqrst A! n@2 n@8 B=pqst A=cad A=abc A! A=abe A! B!|bcde,abcd,abncd,abcdn,abcn,abne,abnepqst
B=tp B! A=abde A=eadc m@4 B=prt A! B!|tp,tpm,tpmeadc,pmeadcrt
A=dec A! B=qt/r B=qps/t A=acedb B! A~|dec,decqpst,qpst
A=baec/_ A! n@8 m@- A=ac/db B?rt A=ab/de n@7 B! A!|baec,baecn,baecn,baecn,baecn,anbde
B=srpq B! m@7 A%bd B=rqps m@7 n@- B=rtq A! n@3 B! B~|srpq,srpqm,srpqm,srpqm,srpqmbd,srpnqmbd,rntqmbd,nmbd
A=a/_ A! B=sp m@- A=cde/_ B=rtspq m@4 A?bcda n@5 A! B!|a,a,am,amn,mn,mnrtspq
B=pqrt B! B=trpq n@- t@4 A%bcde B! A!|pqrt,pqrt,pqrt,trpq,trpqbcde
A=aec/b A! B%qrs B?pst A=bec/_ m@6 B! c> b@0 m@- B%pqrs A! B!|aecb,aecbm,aecbm,aebm,baem,bae,be,bepqrs
A=abd/e A! A=abcde/_ n@- m@3 b> B%tqsp B! A!|abde,abde,abdme,adme,admetqsp,acdmtqspe
A%acd A! A%dce A! A%bae A%bace e@3 B%qr B?pt A! B!|acd,dce,dce,bace,bace
A=acd/_ A! n@4 m@4 m@6 n@- m@3 A=- m@- A!|acd,acdn,acdnm,acdnm,acdm,acdm,acd,_
B=ptqr/s B! A=d/bc m@- A?abce m@8 B=p/qs A! B!|ptqrs,ptqrs,ptqrsm,ptqrsm,pqsm
A=abde A! A~ B=tqps/_ B! B=_/qrst B!|abde,_,tqps,qrst
A%abcde A! A%dbe A! A%aed A!|abcde,dbe,aed
B=psrtq B! m@0 B=stpq A%abd n@2 B~ A! A%dbcae A!|psrtq,mpsrtq,mpnsrtq,mn,mnabd,mndbcae
A%abc A! B=pqrt A~ B! n@-|abc,_,pqrt,pqrt
A?dbca A! B%prst n@- n@3 B! A=cbed m@- A! n@4 B%srpt B!|_,_,n,nprst,nprst,nprstcbed,prstncbed,srptncbed
A%ae A! A%bcde n@- m@5 n@5 A!|ae,ae,aem,aemn,bcmnde
A=bce A! A=bde n@5 n@5 A=abe n@3 A!|bce,bcen,bcen,bcen,aben
A=dcea A! A=ade A~ m@8 n@2 B=pq/rs B!|dcea,_,m,mn,mnpqrs
B%pqrst B! m@- n@5 m@2 B%sp B~|pqrst,pqrst,pqrstn,pqmrstn,mn
A%bcde A! m@8 n@- B=qr n@3 B!|bcde,bcdem,bcdem,bcdnem,bcdnemqr
B%pt B! B%pqt B! m@4 m@5 B%rs m@0 B!|pt,pqt,pqtm,pqtm,mpqt,mrs
B?srp B! B=pst m@- B! B=tspr B~ m@6|_,_,pst,_,m
A=e A! A~ m@5 B=prst B=qrst m@2 B!|e,_,m,m,mqrst
A%abcde A! A%ace A! n@-|abcde,ace,ace
B?pqrs B! A=cdae n@- B%pqrs B! A!|_,_,pqrs,pqrscdae
B=qptr B! n@1 B=qrtp r@7 B=pqrs B! A=- B~ A!|qptr,qnptr,qnptr,npqrs,n,n
B?pqrs B! m@5 A=cabe m@6 A=- A!|_,m,m,m
B%pqt B! A=abc n@- m@3 A=bde A! B%qrp A?dce n@8 A! B!|pqt,pqt,pqtm,pqtmbde,pqtmbden,pqtmn,qrpmn
A=bedac A! A?cedb B=qts B! B=pqst A! A=ac B! A! A~|bedac,bedacqts,qts,pqst,pqstac,pqst
A=abc/_ A! n@1 B=- B! A=cd/_ m@4 n@7 m@0 m@2 B=pqrt B~ A!|abc,anbc,anbc,anbcm,abcmn,mabcn,abmcn,abmcn,mcnd
A=abcde A! A=abce B?spt B%qtsr m@8 m@3 A! B!|abcde,abcdem,abcmde,abcme,abcmeqtsr
A=_/a A! A?abcde m@4 A! B=pqrst A=_/e A! B!|a,am,m,me,mepqrst
A=ea A! A~ n@-|ea,_,_
A=dec A! A?edcab A! A~|dec,_,_
A=acb A! A=bcead A=daec B%qrt A~ B! n@6 B~|acb,_,qrt,qrtn,n
A=_/de A! n@5 B%qpstr B! A=eb/_ A! B%psqt A=_/cb B! A!|de,den,denqpstr,nqpstreb,npsqteb,npsqtcb
A=abe A! n@6 B=qrst B! B~ A=abce A!|abe,aben,abenqrst,aben,abcen
B=pst B! B~ n@0 A=c/edb A=ac/_ A! A=ab/dec A! m@6 A=bcea/_ A!|pst,_,n,nac,nabdec,nabdecm,nbmcea
B?pst B! B=_/tprq B! m@8 n@7 n@- B~|_,tprq,tprqm,tprqmn,tprqm,m
A=bcde A! A~ B%qt n@6 m@4 B! B%pq m@7 m@3 B!|bcde,_,n,nm,nmqt,nqtm,nqtm,npqm
B=qprt B! n@7 m@6 B=pqrt A=b/d A! B!|qprt,qprtn,qprtnm,qprtnmbd,pqrtnmbd
A=abde A! n@6 A=eca A! n@- B?sqtr B! B%pqrs m@3 m@3 B!|abde,abden,enca,eca,eca,ecam,ecam,ecampqrs
A=aec A! A=abce B=_ m@0 B=- A~ B!|aec,maec,m,m
B=pqrst B! n@0 n@- B=stqp A=ab/d B! A!|pqrst,npqrst,pqrst,stqp,stqpabd
A=bace A! A=db B%rtq B! A=_ B~ A!|bace,bacertq,bace,_
A=a/ed A! n@1 n@0 m@4 B%pqrs A=acde/_ A! A=cae/b m@0 A! m@6 B!|aed,aned,naed,naedm,namcde,mnacde,mncaeb,ncaebm,ncaebmpqrs
B=pqrs B! B=qs A=- B! A!|pqrs,qs,qs
A%bce A! A~ m@- B=sqr B! n@2 B=pqt B=pq B~ m@-|bce,_,_,sqr,sqnr,n,n
B=rptqs B! A%ecbd B=qrst B! m@6 A!|rptqs,qrst,qrstm,qrstmecbd
A?ce A! B=prt A=bcde m@- A! A~ B=pqrt B=qt B! n@2 B=tqpr B!|_,_,bcde,_,qt,qtn,tnqpr
A=_/acd A! A~ n@8|acd,_,n
A=- A! A~ B=pqst/_ B! B=_/prt B!|_,_,pqst,prt
B=p/qrt B! B=- A=_/ade A?cda m@3 A! B!|pqrt,pqrmt,pqrmt,m
B=tsq/r B! m@3 m@3 A=dce/_ n@7 A! B=s/q A?dcab B! B~ A!|tsqr,tsqmr,tsqmr,tsqmrn,tsqmrndce,smndceq,mndce,mn
B%tp B! A%bce B%srqt m@- B! m@- A%bce m@0 A!|tp,tp,srqt,srqt,msrqt,msrqtbce
B=rt/sqp B! A=abcde B=_/srt B! B=r/_ B! A!|rtsqp,srt,r,rabcde
A=edb A! A=deabc B=r/_ B! A=- A! B~|edb,edbr,r,_
A=acde/_ A! B=- m@- B! B=p/rt A=ea/bd A=c/deb A=e/d m@6 B! A!|acde,acde,acde,acdem,acdemprt,emprtd
A=ace A! A=bde m@- m@- A!|ace,ace,ace,bde
A=bdce A! m@- A=cd B=pqrs A~ m@- B!|bdce,bdce,_,_,pqrs
B%qst B! A=_/ec n@- m@4 A! A=_/eac A!|qst,qst,qstm,qstmec,qstmeac
A%bcde A! B=str n@0 m@2 n@5 B! B=qrt n@- B!|bcde,nbcde,nbmcde,bmcden,bmcdenstr,bmcdestr,bmcdeqrt
B=qpr/t B! A=abce A! A=dea B=s/tp A! B!|qprt,qprtabce,qprtdea,tdeasp
A=bcde A! A=ae m@- n@1 A! n@-|bcde,bcde,bncde,nae,ae
A=bd A! m@- B=- A=_ m@3 A=abde A! m@3 B!|bd,bd,bdm,abdme,abdme,abdme
A%bdec A! n@- B=ps/_ m@- B! n@2|bdec,bdec,bdec,bdecps,bdnecps
B%pqt B! m@4 B%tr B! B%prst B!|pqt,pqtm,trm,prmst
A=ac A! B%tq A?bcde B! A! B%qrst A=dbae B! A!|ac,actq,tq,qrst,qrstdbae
A=_/dcae A! n@4 m@2 m@- m@0|dcae,dcaen,dcmaen,dcaen,mdcaen
A%a A! A%ec A~|a,_
A?cd A! m@5 n@6 B=_/pqrst B!|_,m,mn,mnpqrst
A=adb A! m@5 n@4 B%sqt n@2 B!|adb,adbm,adbmn,adnbm,adnbmsqt
B=prt B! m@8 B=pt m@2 A=dace B=qrs A! B!|prt,prtm,prmt,prmtdace,qrmdaces
B=qp/r B! B?prt A=ceb/ad B! B=_/pqrs B=pq/r B~ A!|qpr,_,_,cebad
B?pqst B! n@5|_,n
A=bcd A! n@8 n@- A=edca B%qr n@4 A! B!|bcd,bcdn,bcd,bcdn,ednca,edncaqr
B=st B! B=- A=b/cd A! m@- A=b/de A=- A! m@5 m@- A=_/ad A! B!|st,stbcd,stbcd,st,stm,st,stad,ad
A%bcd A! A%abc A%abce n@6 m@- n@4 A%edabc d@7 m@1 B?t A! B!|bcd,bcdn,bcdn,bcdn,bcnd,bmcnd,emdnabc,emdnabc
A=abec A! A=- A! A=abcd B=qr/st A=abcd B! A!|abec,_,qrst,qrstabcd
B=qrst B! m@1 m@2 n@6 A=b/ecd n@3 A! m@3 B=pr A=abd/e A! B!|qrst,qmrst,qrmst,qrmstn,qrmnst,qrmnstbecd,qrnmstbecd,qrnmstabed,prnmabed
A%abd A! n@4 m@- m@-|abd,abdn,abdn,abdn
B=pq/st B! B=- B=p/qr B! B~ A=ea A=- n@3 A?bcde A!|pqst,pqr,_,n,n
A%de A! A%ea m@4 B=tp n@- A! B!|de,dem,dem,eam,eamtp
B=- B! B~ m@- A=ac n@7 m@- A!|_,_,_,n,n,nac
A%aceb A! m@7 A%ace m@0 c> B=tps m@7 B! A!|aceb,acebm,maceb,maeb,aebm,aebmtps,aemtps
B=st B! A=ac/de A! A=cab/e m@1 B=qsrtp A! s@8 B!|st,stacde,smtacde,smtceab,mtceabs,mrtceabqsp
B=_/srt B! B=rst/_ n@8 B~ A=b/ed A?bde n@1 A!|srt,srtn,n,n,n
B=qrsp B! B~ A=bad/ec n@7 n@- n@7 A!|qrsp,_,n,_,n,nbadec
A%bcde A! B=qpt A%abde n@5 A! B!|bcde,bcden,abden,abdenqpt
A=ac A! m@8 n@1 n@- n@- A?ae A! A=bacd A!|ac,acm,ancm,acm,acm,m,mbacd
A=ad A! B=pqrt B=- B! B=- B!|ad,ad,ad
A=acd/e A! B=_/ptr B! B=ptsq/_ B! B=t/sp B!|acde,acdeptr,acdeptsq,acdetsp
A=bdc A! A~ B%trsp n@2 n@3 m@1 n@4 B!|bdc,_,n,n,nm,mn,mntrsp
A%be A! B=ptsqr n@- A~ m@0 B!|be,be,_,m,mptsqr
A%abde A! A%edcb A! A%be A%e A!|abde,edcb,e
B?qrt B! B=rpqs B! m@2 B=pqrst B!|_,rpqs,rpmqs,pmqrst
A=ed A! B?qpt A=bdeca B=rst n@6 B! A!|ed,edn,ednrst,bdnrsteca
A=abe A! m@8 B?pqrs B! A=bce B~ A!|abe,abem,abem,abem,bcem
B=st B! B=pqs n@8 B=prs A=- m@2 n@3 B! A!|st,stn,stmn,stmn,prsmn,prsmn
A=- A! B=qrps A=abcde A! A=aedcb A! B?pqst A=cb A! B! m@4 A=abce A!|_,abcde,aedcb,cb,cb,cbm,abmce
A=cde A! B=- m@8 A~ B! n@- n@0 m@1|cde,cdem,m,m,m,nm,nm
A=_/dcb A! B%prs B%qp n@6 A~ B%rqs B! m@4|dcb,dcbn,n,nrqs,nrqsm
A=abd A! B=pqrs m@1 B!|abd,ambd,ambdpqrs
B=qprs B! m@- A?dcae B=qpt A! n@4 A?bde B! A!|qprs,qprs,qprs,qprsn,qpnt,qpnt
A=dbea/_ A! A~ n@- m@1|dbea,_,_,m
A%abde A! n@- A%ade A~ m@-|abde,abde,_,_
A%a A! A%abc B=p/qr m@- B=prs/_ n@4 B! B=t/p A! A%abcde B~ A!|a,a,an,anprs,anprsbc,anbc,anbcde
A%bc A! A?dbac B=pqrs m@- m@- B! B=- n@- A! B=pqrst B!|bc,bc,bc,bcpqrs,bcpqrs,pqrs,pqrst
B=spt B! B=- A%bcde A%ac A! B!|spt,sptac,ac
B=pqrt B! n@- A?bcde A! A%eabdc A~ B=trpsq n@7 B!|pqrt,pqrt,pqrt,pqrt,pqrtn,tnrpsq
A%abcde A! A%acde B%pr B%tpr B! A!|abcde,abcdetpr,acdetpr
A=_/bce A! B?p B%qrst B! m@2 n@2 A=cb/ed B%pqr B! A!|bce,bceqrst,bcmeqrst,bcnmeqrst,bcnmepqr,nmepqrcbd
B=pq/rst B! A=_/a B=qr/t n@7 m@4 A=_/bc A! A~ B!|pqrst,pqrstn,pqrsmtn,pqrsmtnbc,pqrsmtn,qmtnr
A=bc/de A! A~ B=qts B?pqr B!|bcde,_,_
A?abcde A! n@0 B=- n@8 n@5 A=abcde B=prst B=pqt B=- A! B!|_,n,n,n,nabcde,nabcde
B=pqst B! A?ca A! A%adbce A%abe n@5 n@6 A!|pqst,pqst,pqstn,pqstn,pqstnabe
B=pqrt B! m@- A=- B~ n@2 A=abc/e A! n@2 n@5|pqrt,pqrt,_,n,nabce,abnce,abcen
A%ae A! B=q/rt B! n@4 B~|ae,aeqrt,aeqrnt,aen
A=abcde A! B=rst A=abde B=pr A=bde m@- B=qsp A! B!|abcde,abcde,bde,bdeqsp
B=qrts/p B! n@2 A=abc/e A=abc/de m@5 n@5 A! B~ n@0|qrtsp,qrntsp,qrntsmp,qrtsmnp,qrtsmnpabcde,mnabcde,nmabcde
B=p/t B! B=spqrt/_ m@- A%dbec n@2 A! B! m@0 A~ B=_/rst r@8 B!|pt,pt,ptn,ptndbec,spndbecqrt,mspndbecqrt,mspnqrt,mspnqtr,mnrst
B%tq B! B~ m@6 A=_/daec A!|tq,_,m,mdaec
B?prq B! A=- A! B~ m@4 A=abe A!|_,_,_,m,mabe
A=_/bcde A! n@6 m@0 A~ n@3 B=tq B!|bcde,bcden,mbcden,mn,mn,mntq
A=cd A! A=aebd B=qs n@6 A=abcde n@2 A=bde B=p B! A!|cd,cdn,cdn,cdnp,bdnpe
A=abce A! B=pqst/_ n@2 A=abde B=- B=r/q A~ m@8 B!|abce,abnce,n,nm,nmrq
A=badec A! m@4 A=abe A=cdbe m@5 B%qt m@2 B! A!|badec,bademc,badecm,bamdec,bamdecqt,mcqtdbe
B%rsp B! m@1 B%rst B~ m@5 n@5 m@1 m@7|rsp,rmsp,m,m,mn,nm,nm
B=qrt B! B=pst n@3 B! m@4 n@- A=dcb A!|qrt,qrtn,pstn,pstnm,pstm,pstmdcb
B=rptqs B! B=- r@3 B!|rptqs,ptqrs,_
B=pqrs B! A%dace B=pq B! A! B~ A%eadc A!|pqrs,pq,pqdace,dace,eadc
B=tsrp B! A=abcd m@3 B=rt A=- n@3 A! B!|tsrp,tsrmp,tsrnmp,tsrnmp,rnmt
A=de A! n@3 B=pts B! m@0 B=pqrst B! m@1 A=cde A!|de,den,denpts,mdenpts,mdenpqrst,dmenpqrst,cdmenpqrst
A=abe A! B%qrsp A=d B! A!|abe,abeqrsp,qrspd
B=qrt B! B=qrst r@6 B! n@6 m@3 A=ade n@8 B=rsqtp B! A!|qrt,qtr,qstr,qstrn,qstmrn,qstmrn,sqtmrnp,sqtmrnpade
B=qst B! B=- B~ A=bd/_ A! A~ n@8|qst,_,bd,_,n
A%abcd A! m@0 A?deac A%ecdab B=qt n@1 A! A~ m@- B!|abcd,mabcd,mnabcd,mnecdab,mn,n,nqt
A=dac A! A~ m@1 B=_/rt B!|dac,_,m,mrt
B=spq B! A=abcd A! A=ec m@- A=abcde A!|spq,spqabcd,spqabcd,spqabcde
A=cbd A! A=adce A! A=abe m@3 m@0 B=prs B=tsqr A! m@6 A=ace B! A!|cbd,adce,adcme,madce,mabe,abem,abemtsqr,acemtsqr
A%bce A! A%abcd B%qp A! B! m@1|bce,abcd,abcdqp,ambcdqp
A=_/ae A! B=strp/_ n@4 A=d/aceb A! A=_/cdba A! B!|ae,aen,acendb,cndba,cndbastrp
A%acb A! m@3 B=t/pqs A%abde A~ B!|acb,acbm,m,mtpqs
A?ab A! A=ca/be A! n@2 A=c/ed m@1 A=a/db A!|_,cabe,canbe,cmanbe,mandb
A%eac A! n@- A%abce B=_/rqs B! A!|eac,eac,eacrqs,abcrqse
B=qrst B! n@0 A=b/d B=pqst m@- A! B! A=- A=c/deba n@5 A=abcd/e A!|qrst,nqrst,nqrst,nqrstbd,npqstbd,pqstbnd,pqstabncde
B=pqrst B! n@1 B?prt n@4 m@7 B! B=pqst n@- B!|pqrst,pnqrst,pqrsnt,pqrsntm,nm,m,mpqst
A=abde A! m@2 A=abce A! A=adbe B=- n@6 A! m@6 A=bcde B! A!|abde,abmde,abmce,abmcen,adbmen,adbenm,adbenm,bcdenm
B=p B! A=abde A?bcde B=tp A! n@- A=bc A=acdb A! B!|p,p,p,pacdb,tpacdb
A?be A! m@- A=bacd B=prtqs n@- A=cbad A! B!|_,_,_,cbad,cbadprtqs
B=_/pqrst B! n@6 A=abcd/e A! m@2 n@2 B~|pqrst,pqrstn,pqrstnabcde,pqmrstnabcde,pqnmrstabcde,nmabcde
A=ace/_ A! A=cad/_ n@4 A~ m@3 B=pqrs B! B=pqrst m@3 m@4 B!|ace,acen,n,nm,nmpqrs,npqmrs,npqrms,npqrmst
A%edab A! m@1 B%prst A%bcd A! A%bcde B! A%bd A~ B%prts B!|edab,emdab,bmcd,bmcdprst,mprst,mprts
A=bde A! B=p/qr A=ecdb A~ B!|bde,_,pqr
A=- A! m@8 n@2 B=ps/qrt n@- B!|_,m,mn,m,mpsqrt
A=abcde A! A?ace m@5 A! A=- n@7 m@7 B%pqrst B! A!|abcde,abcdem,m,mn,nm,nmpqrst,nmpqrst
B?qstp B! m@4 A=deac B=pqr/t B=_/ptrq B! A!|_,m,mptrq,mptrqdeac
B%pqrt B! B~ A=a/be A! A?cde A!|pqrt,_,abe,_
B=ps B! n@8 A=abcde n@8 B~ m@0 A!|ps,psn,psn,n,mn,mnabcde
A=acde A! A=bdac m@6 m@1 A!|acde,acdem,amcde,mbdac
B=qrst B! A=ced B~ A=abd A=acd A!|qrst,_,acd
A=abcde A! m@7 n@- A~ B=qptr B=pqst B!|abcde,abcdem,abcdem,m,mpqst
A=- A! B%qpst A=bce A~ B%prs B!|_,_,prs
A=ea A! B%rst A=bde m@0 A~ B!|ea,mea,m,mrst
B?p B! B=rqstp B! A=a/bc B=pstr m@0 A! B!|_,rqstp,mrqstp,mrqstpabc,mpabcstr
A=ade A! A~ n@5 B=qptr B!|ade,_,n,nqptr
B=pqrt B! B=pqst B! A=adebc m@- B=qrt B=qs B! A!|pqrt,pqst,pqst,qs,qsadebc
B=- B! A%beac A%cde n@- A! A%eca A! n@5 n@7 m@2|_,_,cde,eca,ecan,ecan,ecman
B=pq B! A=bed A! B~ n@0|pq,pqbed,bed,nbed
B=prt/_ B! B=tr/p m@- A=a B~ A! A=aecd A!|prt,prt,_,a,aecd
A=dbeca A! m@7 n@1 A=bcd A=- m@6 A! n@0 A~|dbeca,dbecam,dnbecam,dnbecam,nm,nm,nm
A=abde/_ A! B=qtp B! B=pt B=rqp m@0 n@5 B!|abde,abdeqtp,mabdeqtp,mabdenqtp,mabdenrqp
A=bcd A! B=qr/_ n@- n@2 A=abcd A! B!|bcd,bcd,bcnd,abcnd,abcndqr
B=pqrst B! B=pst B=qtr m@8 B!|pqrst,pqrstm,qtmr
B%prt B! B%pqt n@2 n@4 n@6 B%spq n@- B! n@-|prt,prnt,prtn,prtn,prt,spq,spq
A%ecabd A! A~ B%pqrst B!|ecabd,_,pqrst
B=qs B! B=qrt n@2 B! A=_/ab m@7 B=prstq B=qs B~ A! A=ec/_ A!|qs,qsn,qnrt,qnrtm,nm,nmab,nmec
A=cbea A! A=ac B=rsp/t A=cd A=dca A! B!|cbea,dca,dcarspt
B=rtq/s B! B=pqr/st B=qrts/p B?rtqp B=p/rt B!|rtqs,prt
B=qpt B! B=pqst B! B=pqrst p@2 B! B=qr B~|qpt,pqst,qspt,qrspt,_
B=- B! B=pqts B! n@0 m@- m@6 A=b/cd A!|_,pqts,npqts,npqts,npqtsm,npqtsmbcd
A=ace/_ A! n@2 B%pqrst n@- B! A~ n@- B%psq s@1 B!|ace,acne,ace,acepqrst,pqrst,pqrst,psqrt,psq
A=abde/c A! n@7 A~ n@3|abdec,abdecn,n,n
A=bced/_ A! n@8 B%qst B! B~ m@0 A=abc/de A!|bced,bcedn,bcednqst,bcedn,mbcedn,mabcnde
B%t B! A=_/abde A! A=cda/eb B%pqrt B! A!|t,tabde,pabdeqrt,peqrtcdab
A=abcd A! A~ n@5 m@7|abcd,_,n,nm
B=qrts/_ B! n@3 B=_/q s@8 A=- B=p/qrst m@6 A! B!|qrts,qrtns,qrtns,qrtnsm,qrtnsm,nmpqrst
B=s B! A%cabd n@- A! A?cbed A!|s,s,scabd,s
B=qrs B! m@- A=ba A! A=abce m@4 b> A!|qrs,qrs,qrsba,qrsbma,qrsma,qrsmabce
A=beacd A! B%prst A=abde A! n@3 B!|beacd,abde,abdne,abdneprst
B=pqrt B! m@1 A%bcae B=pq n@0 m@- A! m@- B!|pqrt,pmqrt,npmqrt,npqrt,npqrtbcae,npqrtbcae,npqbcae
A=abde A! n@- B%qtp A=- B! B%tpsq A! p@2 A=abce A! B!|abde,abde,abdeqtp,qtp,qtp,qtpabce,tpsabceq
A=_/ad A! A=bd/_ B%qtp B! m@5 B%pq A! m@- A=d/ca B! A!|ad,adqtp,adqtpm,qtpmbd,qtpbd,pqbd,pqdca
A=_/de A! m@- B=pr B! A=_/abde B=qtrs A! A=ac/e A! B! B=prs B!|de,de,depr,abdepr,eprac,eqtracs,epracs
B?rt B! B%st m@3 B! n@-|_,m,mst,mst
B%pqrt B! B%qstrp B%ps B! m@1 A=dbc B%sqt A! m@- A~ n@7 B!|pqrt,ps,pms,pmsdbc,psdbc,ps,psn,sqnt
A=_/be A! m@5 B=sp/r B! m@8 A=d/b B=_/tq A=- B! A!|be,bem,bemspr,besprm,bemtq,mtq
B=_/pqrst B! A%acd n@2 B=_/ps A! B!|pqrst,pqnrst,pqnrstacd,pnsacd
B=pqrt B! A=ade m@3 n@- B=sptq m@2 m@2 q@0 B! A!|pqrt,pqrmt,pqrmt,pqmrt,pqmrt,qpmrt,spmtq,spmtqade
B=- B! n@7 m@1 A%edca A!|_,n,nm,nmedca
B=pqr/st B! A=_/ade m@2 B=r/st A! B!|pqrst,pqmrst,pqmrstade,mrstade
B=pqrt B! B=pqrst n@3 A=b/eca B! n@6 A! A=ade/_ B~ A!|pqrt,pqrnt,pqrnst,pqrstn,pqrstnbeca,nbeca,nade
B=qrs/tp B! B=sr/pq B=p/qrs B! n@4 m@6 n@- A=c/eda A! B=t/_ B!|qrstp,pqrs,pqrsn,pqrsnm,pqrsm,pqrsmceda,mcedat
A%dabce A! A%acebd b> n@3 m@4 A!|dabce,dace,dacne,dacnme,acbnmd
B%pst B! B%sqt B! A=cdbe B%pqrt B! A! A=ab n@2 A!|pst,sqt,pqrt,pqrtcdbe,pqnrtcdbe,pqnrtab
B%qsrpt B! A=acd/e B%prst B~ n@7 A! m@-|qsrpt,_,n,nacde,nacde
B=trqp B! A=- A=abce A=bce A=badc A! B?prt B!|trqp,trqpbadc,badc
B=pt/sq B! B=pqrs/_ p> A=abce n@1 A! B!|ptsq,tsq,tnsq,tnsqabce,nabceqrs
B=tprsq B! m@5 A?abcde A=_/ce n@0 A=e/dc m@7 n@1 B=qst B~ n@1 A!|tprsq,tprsqm,ntprsqm,ntprsqm,tnprsqm,nm,mn,mnedc
B=_/qst B! B~ n@- n@1 A=- A!|qst,_,_,n,n
B=pqst B! n@5 A=- B=rt B~ A=- A!|pqst,pqstn,n,n
A=bd A! A=abce B=pqst B=pqst B! A! B=rpq A=abcd B! B?qrst A! B!|bd,bdpqst,abpqstce,abrpqce,abrpqcd,abcd
B=pqrt B! A=adc/e n@- A! B=pr m@2 B!|pqrt,pqrt,pqrtadce,pqmrtadce,pmradce
B?ts B! A=bc A! n@3 n@3|_,bc,bcn,bcn
A=aeb A! A=cd A! B%rsp B! A=ace A! A=abcde m@6 A!|aeb,cd,cdrsp,acrspe,acrspem,abcrspdem
B=tspq B! n@- A?adbce A! n@- B=prst m@1 B! A%abd A!|tspq,tspq,tspq,tspq,tmspq,mprst,mprstabd
B=sqr B! n@- n@- n@3 n@4|sqr,sqr,sqr,sqrn,sqrn
A=aec A! B=st B! A=cab B=q B=qrps A=ab B=tp B! A! A=- m@- A!|aec,aecst,aectp,atpb,atpb,tp
A%adecb A! m@6 m@5 B%prst n@4 B!|adecb,adecbm,adecbm,adecnbm,adecnbmprst
B=p/qst B! B=qr/s A%cde B! A! B~ A%bd A!|pqst,sqr,sqrcde,cde,bd
B=pqrs B! B=pr s@2 A=abc/de B=rt B! A!|pqrs,pqsr,rt,rtabcde
A%dac A! B=p/qrst n@5 B!|dac,dacn,dacnpqrst
B%pqrst B! B%qrs B~ A%cedb A!|pqrst,_,cedb
A%ade A! B=_/psrt B! n@8 m@- n@7 A~ B=q/rt B!|ade,adepsrt,adepsrtn,adepsrtn,adepsrtn,psrtn,rtnq
B%r B! B%qs m@- m@6 B!|r,r,rm,qms
B=prst B! B=sptr A=be A! A=abcde n@- A! B!|prst,prstbe,prstbe,prstabcde,sptabcder
A%acd A! A%abce A~ n@- m@2 B%qrst m@- B!|acd,_,_,m,_,qrst
B%qtrs B! m@4 B%sptr A=abcde B! A! B%pqrst B! B%tq B!|qtrs,qtrsm,sptrm,sptrmabcde,pqrsmabcdet,tqmabcde
A?eadb A! A=bcda A! B=rt A~ B!|_,bcda,_,rt
A=ebad A! m@4 A=dbec m@4 b@4 A=abcde n@- n@2 e> A!|ebad,ebadm,ebadm,eadmb,eadmb,eandmb,andmb,anbcdme
B=qtp B! m@- A=- n@6 A=abce A=dec A! m@2 n@- B=qrs B!|qtp,qtp,qtpn,qtpndec,qtmpndec,qtmpdec,qmdecrs
A=dbe A! B=qrs/t m@5 B! B~|dbe,dbem,dbemqrst,dbem
A=d/e A! A~ B%rqs B! B%pqt B!|de,_,rqs,pqt
A%cadb A! A%bea m@5 m@- n@7 A! A%abcd n@5 A%ac B=pqrst B! A!|cadb,cadbm,cadb,cadbn,bean,bean,beanpqrst,acnpqrst
B=- B! n@8 m@5 n@6 A=d/_ n@5 A=b/ce A! B=qpsrt B! n@-|_,n,nm,mn,mn,mnbce,mnbceqpsrt,mbceqpsrt
A%deac A! A%bcde m@6 A~ m@-|deac,deacm,m,_
A%bcde A! A~ n@8 n@7 m@- m@1|bcde,_,n,n,n,nm
B=p/qst B! m@- B=p/qrst B!|pqst,pqst,pqrst
A=acde/_ A! n@8 n@6 n@- A=ab/c a> B=qr/_ A! B!|acde,acden,acden,acde,cde,bc,bcqr
A?cdb A! B?t B=pqst B! B=pqrs p@7 n@2 m@6 m@7 p> A~ B!|_,pqst,qstp,qsntp,qsntpm,qsntpm,qsntm,qsntm,qrsnm
B=qpt B! B=- B=prs n@7 B! B=rst B=str A=a/b B! A!|qpt,qptn,pnrs,nstr,nstrab
A=cd A! n@- B=tsqr m@7 n@3 B! B=qrst m@2 s@1 m@8 B!|cd,cd,cdm,cdmn,cdmntsqr,cdmntsqr,csdmntqr,csdntqrm,cdnqrmst
A%abce A! n@1 A%cb b@0 A!|abce,anbce,bance,bcn
A=bce A! n@4 m@1 m@- B=prt/_ n@5 A=abcd n@4 A! B!|bce,bcen,bmcen,bcen,bcen,bcen,abcnd,abcndprt
B%t B! A=bce B%pqt B! A! A=- B%pt A~ n@1 m@4 B!|t,pqt,pqtbce,pqt,pnqt,pnqtm,pntm
B=spq B! m@5 B=trsqp B=tq A=abde B=sqp B=- A! B!|spq,spqm,spqmabde,mabde
B=p/rst B! m@5 A?ace A! m@4 m@-|prst,prstm,prstm,prstm,prst
B=pstr B! A=eadb B~ m@- n@6 A=abde n@2 A! m@0|pstr,_,_,n,n,nabde,mnabde
A=abce A! m@3 A=bce n@1 A! A=abcd B?pt n@8 B?prqt A! B!|abce,abcme,anbcme,nbcme,bcmen,abcmnd,abcmnd
A=c A! A=bcde n@2 m@5 m@2 A! A=a A=cedb n@8 B%prst n@- B! A!|c,cn,cnm,cnm,bcnmde,bcmden,bcmde,bcmdeprst,cmeprstdb
B=tsqr B! n@- n@4 m@-|tsqr,tsqr,tsqrn,tsqrn
A=c/de A! A=cb/_ B=- m@2 m@5 B! B~ m@8 n@- A!|cde,cdme,cdem,cdem,cdem,cdem,cdem,cmb
B=qtp/s B! A=c B=_/pqr m@4 A! A=abc B! m@- n@- A!|qtps,qtpsm,qtpsmc,mcpqr,cpqr,cpqr,abcpqr
A=abde A! B%qst A=abcde n@2 n@2 B! n@8 A! n@0|abde,abnde,abnde,abndeqst,abdeqstn,abcdeqstn,nabcdeqst
A=_/cdea A! B=- A~ n@8 B! n@5|cdea,_,n,n,n
A=acde A! A=ecb e@7 m@5 A!|acde,acde,acdem,emcb
B=tsq/r B! B=_/qrtp A=ecab/_ A=_/adeb A=db/_ A! B=pqt/rs B!|tsqr,tsqrdb,pqrdbts
A=daceb A! A~ n@8 B%ptsq B!|daceb,_,n,nptsq
A=- A! B=p/_ A=de B=_/pqst m@- B=_/pqrts A! B!|_,_,de,depqrts
B=_/tq B! n@- n@- n@2 A=cabed B~ A!|tq,tq,tq,tqn,n,ncabed
B=p B! B=pqst B! m@6 m@0 B=- B!|p,pqst,pqstm,mpqst,m
A=b/_ A! A=- m@3 A=a/e n@8 n@2 A=bcde/_ A! m@3|b,bm,bmn,bmn,bmncde,bncmde
A%cde A! m@- A%cde A! B?rst n@- B! B%spqrt n@5 A%bdca B! A!|cde,cde,cde,cde,cde,cden,cdenspqrt,bdcnspqrta
A=cabed A! m@- B=s/_ B! A~ B~|cabed,cabed,cabeds,s,_
B=trq B! B~ A=bde A=deca A!|trq,_,deca
B=p B! A%ac B=pqr A! A%cbed A! B!|p,pac,pcbed,pcbedqr
A=ecd A! A~ m@4 m@3 B=rqs B! B=srpq B!|ecd,_,m,m,mrqs,msrpq
A=- A! B=pq A=ab B! A! B=r B!|_,pq,pqab,abr
B%qst B! A=ce B%sr B! B?st A=dabe n@2 B! A!|qst,sr,srn,n,ndabe
A%ab A! n@4 A?aeb A%bae B=pqrst B! A~|ab,abn,abnpqrst,npqrst
A=abcde A! m@6 A~ B=pqr B! B=pqrst B!|abcde,abcdem,m,mpqr,mpqrst
B%qr B! A%bceda B~ A! A%be A~ n@- m@3|qr,_,bceda,_,_,m
A=ba A! m@- m@0 A=adb A~ B%tsrq n@- B!|ba,ba,mba,m,m,mtsrq
B=ps/t B! A=_/bde B~ m@4 A=a/ce n@2 A!|pst,_,m,mn,mnace
B=tqs/_ B! B=qrs/_ s@1 B=qrs/_ n@7 B!|tqs,tsq,tsqn,rsqn
B=_/pqrs B! A%abcde B=pr/_ m@5 B! A%abce B=_/tspr B! A!|pqrs,pqrsm,mpr,mtspr,mtsprabce
A?bcd A! B=qs A=a/be B! B=tqsp B! A!|_,qs,tqsp,tqspabe
B%pqrst B! A=- m@7 n@- A=_/abc B%qst n@3 A! B!|pqrst,pqrstm,pqrstm,pqrnstm,pqrnstmabc,qstnmabc
B=r/spq B! B~ n@- m@3 m@4|rspq,_,_,m,m
B?pqrst B! A%ad B=tspq n@8 m@3 B=qrs A%adbc B~ n@6 A! A~|_,n,nm,nm,mn,mnadbc,mn
A=- A! A=dba/c n@6 B=prst B! B=t B! B=p A=- B! A!|_,n,nprst,nt,np,np
B=qpstr B! A=acde A! n@- m@2 A=bdac A! A=dbeca A!|qpstr,qpstracde,qpstracde,qpmstracde,qpmstrbdac,qpmstrdbeca
A?abd A! A~ B%pqs m@- B! n@-|_,_,_,pqs,pqs
B?sqr B! m@5 B?qst m@1 A=bc A! B!|_,m,m,mbc,mbc
A=adeb A! B=- A?bcd B! A! A=abcde A=beca n@- n@8 B?st A! B!|adeb,adeb,_,_,n,nbeca,nbeca
A=adc A! m@- B=_/prt m@5 A=ba B! m@1 A~|adc,adc,adcm,adcmprt,amdcprt,mprt
A%dea A! A%acd A%abcde m@1 A~ m@- m@1|dea,dmea,m,_,m
A=acd A! n@0 A=eba m@1 B=pqs B! A!|acd,nacd,nmacd,nmacdpqs,nmebapqs
A%ecdb A! A%abcde B=trs/q m@2 m@3 B! A!|ecdb,ecmdb,ecdmb,ecdmbtrsq,abcmdtrsqe
A%abcde A! B=qrst A%cadeb A%bde B! B~ m@- A~|abcde,abcdeqrst,abcde,abcde,_
A%ca A! A%abce A%bec a@6 n@7 n@4 A! n@-|ca,ca,can,can,benc,bec
B=pt/q B! B=sq/pr B=- A=cade B=prs/t n@7 n@0 B! A!|ptq,ptqn,nptq,nprst,nprstcade
B=_/pqrst B! B=s/t m@2 B=t/s B!|pqrst,pqmrst,mst
B=_/sp B! m@6 A%a A! B=pr/_ A%ad A! A%aed A! s@2 A%abecd B! A!|sp,spm,spma,spmad,spmaed,pmsaed,maedpr,mabeprcd
B%pqrst B! A=_/cde n@5 B%trp A=- B! A! A~ n@0|pqrst,pqrstn,trpn,trpn,trpn,ntrp
A=abc/de A! m@- n@0 B=qrs/t B! A=_/bcd B=p/tq A=a/cde B! B~ A=ab/cd A!|abcde,abcde,nabcde,nabcdeqrst,nabcdetpq,nabcde,nabcd
A=bce A! A=abde m@- n@6 B=stprq n@3 A! A~ B!|bce,bce,bcen,bcen,abden,n,nstprq
B%tpqr B! n@0 n@- A%cde A%cbea n@2 A!|tpqr,ntpqr,tpqr,tpnqr,tpnqrcbea
A=abcde A! n@6 A=bcd B=pq n@0 A! B=rpt B!|abcde,abcden,nabcde,nbcd,nbcdrpt
A=acbd A! B?ptq n@1 A=dbaec B=pqst B! A!|acbd,ancbd,ancbdpqst,ndpqstbaec
B%tsqp B! B~ m@- n@8 n@8 n@8 n@-|tsqp,_,_,n,n,n,_
A%cde A! A~ B=prs n@4 m@1 B!|cde,_,n,nm,nmprs
A=_/abcde A! m@- B=rtpq B! m@0 B~|abcde,abcde,abcdertpq,mabcdertpq,mabcde
B=qrt/_ B! m@1 A=bc B=t/srp A! B!|qrt,qmrt,qmrtbc,mtbcsrp
A=abcde A! A~ B=prst B! n@2 B=prq B=qrs B=- B!|abcde,_,prst,prnst,n
A?ace A! A~ m@- B%str B!|_,_,_,str
A=a/bc A! m@3 A=_/bde B=prt B! B~ A~|abc,abcm,abcmprt,abcm,m
A%abcd A! m@- B=q/psrt B! m@7|abcd,abcd,abcdqpsrt,abcdqpsmrt
A?abc A! n@- B?qtr B=_ A~ B! m@4 B=srp B!|_,_,_,_,m,msrp
A=dcbe A! A=bdace n@4 A! B=qrst B=pqrst A?de B! c@7 A! n@0|dcbe,dcben,bdacen,bdacenpqrst,bdaenpqcrst,npqrst,npqrst
B=pqrst B! B=qrs B! m@3 m@3 m@5 B~|pqrst,qrs,qrsm,qrsm,qrsm,m
A%abd A! m@- B%prst A%_ A%de n@5 B%prst A! B!|abd,abd,abdn,den,denprst
A%ed A! B=tpr B! B=pqrt A~ B!|ed,edtpr,tpr,pqrt
B=psr B! A=eacb A! A=ce B~ A! A=cde A=abce A!|psr,psreacb,eacb,ce,abce
B=qtpr B! A=- B=- n@- m@- B! m@5 m@6 A! m@- A=ac/eb A!|qtpr,qtpr,qtpr,_,m,m,m,_,aceb
B=qrt B! m@7 A=ecbda A=ca n@0 n@4 m@- m@5 A! A=bc A!|qrt,qrtm,nqrtm,qrtmn,qrtn,qrtnm,qrtnmca,qrtnmbc
B=tsp/_ B! B~ A=ce A=abde n@- A!|tsp,_,_,abde
B=- B! A=abcde n@7 B=pqrst/_ A! m@6 A~ m@- B!|_,n,nabcde,nabcdem,nm,n,npqrst
B=- B! B~ m@8|_,_,m
B%tpq B! B%ptqr p@1 B%pr n@- B%prst B~ n@3|tpq,tpq,tpq,_,n
B=tsqp B! A=a B=pqrs B! B=rst B! A!|tsqp,pqrs,rst,rsta
A%bcde A! m@8 A~ m@5|bcde,bcdem,m,m
A=dae A! n@0 n@5 B%rq A=abcd A! B! n@-|dae,ndae,daen,anbcd,anbcdrq,abcdrq
A=abc A! B=tpr m@0 B=- A=cdbae B=pst B! A!|abc,mabc,mabcpst,mcpstdbae
A=abce A! A~ m@5 m@4 B=rtsp B!|abce,_,m,m,mrtsp
B=pqst B! n@6 B=pqst B! A=dcae A!|pqst,pqstn,pqstn,pqstndcae
B=- B! m@- m@1 n@1 B=- B! n@- A?c n@7 A!|_,_,m,mn,mn,m,mn,mn
A=ea A! A=acd A! A=bcd n@3 B%pqrst B! A!|ea,acd,acdn,acdnpqrst,bcdnpqrst
B%prt B! B%srpq B%psr B%tpr n@- B%rs B! n@4 n@8 m@- n@6|prt,prt,rs,rsn,rsn,rsn,rsn
B=s/tp B! B=qtr/_ A=cadbe B! A! B=rs/t m@4 n@- B!|stp,qtr,qtrcadbe,qtrcmadbe,qtrcmadbe,rcmadbest
A=acde/_ A! n@8 n@2 B=_/psq A?bed A! A=abc/d A! n@6 B! n@2 A=- A!|acde,acden,acnde,n,nabcd,abcdn,abcdnpsq,abncdpsq,npsq
A%eba A! n@- A%abe A! B=- m@2 B!|eba,eba,abe,abme,abme
B=t/rqsp B! B=ps/q m@8 n@6 B! B=pq/rs B! m@3|trqsp,trqspm,trqspmn,qmnps,mnpqrs,npqmrs
B=pqr B! m@0 m@7 B=pqr B! A?bcde A!|pqr,mpqr,pqrm,pqrm,pqrm
A=acd A! A=bce A=abcde A! A=caeb A! B=tpq B! B=rqpts B=pqrst B!|acd,abcde,caeb,caebtpq,caebpqrst
B=psrq B! B=ps A=bcd m@- m@6 m@- B! n@- A?bc A=abcde A!|psrq,psrq,psrqm,psrq,ps,ps,psabcde
A%abce A! B=pr/st n@3 A%ad b> n@5 A! B!|abce,abcne,acne,acen,an,anprst
A=abc A! A=acb A! m@4 A~ B%pqrst B!|abc,acb,acbm,m,mpqrst
A=ace A! A?ecad B=pqs n@0 n@3 A! A=bcd B=pt B=ptqr B=qptr A! B!|ace,nace,acen,n,nbcd,nbcdqptr
A%edc A! n@7 B=_/pq A%abcde B=p/st n@5 B! m@- n@2 A!|edc,edcn,edcn,edcnpst,edcnpst,edncpst,abncpstde
B=psq/_ B! A=_/de B=qrst/_ B! m@- A! B=r/tsp m@4 B=qs/rpt B!|psq,qrst,qrst,qrstde,qrstmde,qsmderpt
B=- B! B~ m@3 m@7 m@- A%db A!|_,_,m,m,_,db
A?abe A! B%rt n@6 m@1 m@1 A=_/bcde n@6 A! B!|_,n,nm,nm,mn,mnbcde,mnbcdert
A=db A! A=decb n@- n@1 A! B=pqrt/_ A=abe n@3 m@6 n@7 A! B!|db,db,dnb,dnecb,decnb,decnbm,decbmn,abmne,abmnepqrt
A=ed A! B=pt B! A=eac A! A=bc n@4 n@7 B=pqrs m@7 B! A!|ed,edpt,eptac,eptanc,eptacn,eptacnm,epacnmqrs,pbcnmqrs
A%cadb A! A%abde n@5 A! n@2 A%abc B=qs n@- A! B!|cadb,cadbn,abden,abnde,abde,abc,abcqs
A%bdce A! B?ps A%dcea m@- B! B=pqt A! B!|bdce,bdce,bdce,dcea,dceapqt
B%tr B! A?dbeca n@4 B%qrst A=ade B! B%tq m@- n@8 A! A=abde s@5 A! B!|tr,trn,qrnst,qrnst,qrstn,qrstnade,qrtnasde,qrtnasbde,tqnabde
A=abcde A! m@8 m@- m@6 m@2 B=- B! n@5 A=- A!|abcde,abcdem,abcde,abcdem,abmcde,abmcde,abmcdne,mn
A=ab/c A! A=ab/cde A=a/eb B?rst A~ m@3 m@3 B!|abc,_,m,m,m
A%eda A! A%abcde n@- A! A%ecad A! B%qtp B%ptsq A%abd A%bde B%prt m@- B! A!|eda,eda,abcde,ecad,ecad,ecadprt,bdeprt
B=pqrst B! m@6 A=abcd A! A=abcde A! A~ B=pr B!|pqrst,pqrstm,pqrstmabcd,pqrstmabcde,pqrstm,prm
A%dea A! B%rst B%s B! m@6 B~ m@6|dea,deas,deasm,deam,deam
A%eac A! A%adeb A! A~ m@7 B=p/sq B!|eac,adeb,_,m,mpsq
A=- A! A=abcde m@- A! A=abce B=pqrst n@6 n@5 B! B=psq A=abcd B! A!|_,_,abcde,abcden,abcden,abcdenpqrst,abcdenpsq,abcdnpsq
B=r/t B! A=b B~ A! n@- A=acd A! A=edac A!|rt,_,b,b,acd,edac
B=- B! B=pr A%abd B=qs A! B! A%ace A!|_,abd,abdqs,aceqs
A=abcde A! n@7 n@1 A=acde A! A?cedb A!|abcde,abcden,anbcde,ancde,n
A=- A! B?qrp m@- B! m@-|_,_,_,_
B=tsq/_ B! B=pqrt/_ n@6 A=ace s@3 m@8 B! n@8 m@5 B=rt/q B=- B! A!|tsq,tsqn,tqns,tqnsm,pqnmrt,pqmrtn,pqrtnm,nm,nmace
B=ps B! A=daebc/_ A?ebd A! A~ B=qptsr B! m@6 B=pr B! m@1|ps,ps,ps,qptsr,qptsrm,prm,pmr
B=rpqs/_ B! m@2 n@0 m@4 A=bcd B=qrt/_ B=_/pst A! m@7 B!|rpqs,rpmqs,nrpmqs,nrpqms,nrpqmsbcd,nrpqsbcmd,nbcmdpst
B=qrt B! A%eb A! B~ A%abdc m@4 A!|qrt,qrteb,eb,ebm,abmdc
A=ebac A! A~ m@- B%p m@5 B%tp B!|ebac,_,_,m,mtp
B=- B! A=b/cde n@4 A! A=a/eb A! n@-|_,n,nbcde,neab,eab
B?pqrt B! B~ A=bed A=be A!|_,_,be
A%dca A! m@6 A~ m@7|dca,dcam,m,m
B=_/pqrs B! B=q/rt A=acde B=p/qrt B! A!|pqrs,qrpt,qrptacde
A=_/eca A! B=pqt A=a/cd A=a/edcb A=ac/de A=a/ebd A! B!|eca,eabd,eabdpqt
B=qrst B! A=abd B=prst B=qspr n@- B~ n@- n@3 A!|qrst,qrst,_,_,n,nabd
A=abcde A! m@2 n@5 A~ B%rq B%pqrs B!|abcde,abmcde,abmcdne,mn,mnpqrs
B=p/rt B! A%decb m@5 A%edc m@- A! n@4 n@4 B=pqrt/_ B! n@-|prt,prtm,prt,prtedc,prtendc,prtendc,pendcqrt,pedcqrt
A=abc/de A! A~ n@0 B=- m@5 B!|abcde,_,n,nm,nm
B=tpqsr B! B=pqs m@7 A%acb p@0 B=pqst B! A!|tpqsr,tpqsrm,ptqsrm,pqsmt,pqsmtacb
B%pqrst B! B%srtp B%ptsr A%abcde B! B~ m@6 A!|pqrst,ptsr,_,m,mabcde
B=pq B! A=de B=prs B! m@7 m@- n@5 A!|pq,prs,prsm,prs,prsn,prsnde
B=prst B! B=qs B! n@1 B=prsqt A%abcde A! B~|prst,qs,qns,qnsabcde,nabcde
B=qtrs/_ B! A=- m@1 B=_/spqtr n@- n@2 m@0 A! B!|qtrs,qmtrs,qmtrs,qmntrs,mqntrs,mqntrs,mnspqtr
A?abce A! A=eda n@- A=acd B=qrs n@3 B! A!|_,_,n,nqrs,nqrsacd
A=dc A! B%qrt A=bcae B! B~ A! m@6 A?ecb A!|dc,dcqrt,dc,bcae,bcaem,m
A%acde A! m@- B%qrst B%qrtp B! m@0 m@1 A%abcde n@- A!|acde,acde,acdeqrtp,macdeqrtp,amcdeqrtp,amcdeqrtp,ambcdqrtpe
A%abde A! B=_/pst B! B=rt/_ m@3 n@- A?acd A%bcde A%_ A! B!|abde,abdepst,abdmepst,abdmepst,mpst,mrt
B=pqrs B! B=tqprs A?edca m@- m@5 A! B?qr B=pqt B=pqrst B! n@6|pqrs,pqrs,pqrsm,pqrsm,pqrsmt,pqrsmtn
A=bc/e A! A=bd/e n@6 A! B=r A=d/be A~ B!|bce,bcen,bend,n,nr
B=r/tq B! B=_/sq n@- B! B=ps/_ B!|rtq,rtq,sq,ps
B%stpr B! A=_/adeb m@3 B%pqt B! B%pqst A=bce/_ B~ n@4 A!|stpr,stpmr,pqtm,m,mn,mnbce
A=cde A! n@1 A=ade n@3 B%qrt m@- A=- B! A!|cde,cnde,cden,cden,cdenqrt,nqrt
A?acde A! A~ m@1 m@4|_,_,m,m
B=ps B! n@- A=bcde/_ A! B=pr s@5 A=b/eadc A! m@4 B!|ps,ps,psbcde,pbcdes,pbseadc,pbsemadc,pbemadcr
A%ed A! A%bdc A~ m@7 B%qrt n@7 n@0 B!|ed,_,m,mn,nm,nmqrt
B%prt B! m@- A=ecadb n@1 B%p A=acde m@6 B! m@5 A=abcde A!|prt,prt,pnrt,pnrtm,pnm,pnm,pnmabcde
B?pqst B! B~ n@- A=cab/de A!|_,_,_,cabde
B%rtpq B! m@6 A%abcde A! A%bde b> d@1 A!|rtpq,rtpqm,rtpqmabcde,rtpqmacde,rdtpqmace,rtpqmbe
A=- A! A=a n@6 m@4 A!|_,n,nm,nma
A=abcd/e A! m@2 m@4 n@- A~ n@1 m@6 n@3|abcde,abmcde,abcdme,abcdme,m,mn,nm,mn
B=- B! n@4 A%eabd B?rs m@4 n@0 B=_/qp A?abce A! B=pq/r A%ac m@- B! A!|_,n,nm,nm,nm,n,npqr,npqrac
A%cd A! B=- A%dacb B! B=qrs/_ A%ebcda A! B!|cd,cd,ebcda,ebcdaqrs
B=t B! A=bc/de A! A=a/ce B~ m@7 A! A=acd/_ A!|t,tbcde,bcde,bcdem,cema,macd
A=eab A! m@1 A=ade A!|eab,emab,made
B%qrs B! A=ab A! A=- B%prst B! B%tqp A~ B!|qrs,qrsab,prsabt,prst,tqp
A=abcd A! B=pqs/_ B! B=_/rt n@3 m@8 n@7 B~|abcd,abcdpqs,abcndpqs,abcndpqsm,abcdpqsnm,abcdnm
A%acd A! B=tprs A%acd A%ebdac B=psrt B! A!|acd,acdpsrt,ebdpsrtac
B%rt B! m@- A=aebd m@7 A=ab B%ps B! n@5 A!|rt,rt,rtm,psm,psmn,psmnab
B=p/qrt B! m@6 A=dbc B=qrst/_ A! B!|pqrt,pqrtm,pqrtmdbc,mdbcqrst
B%pq B! B%rqsp A=acde/_ B! A! B%qrst p@8 A~ B!|pq,rqsp,rqspacde,rqsacdep,rqsp,qrst
B=prs B! B=qs B=rsq B! A%bc A!|prs,rsq,rsqbc
B=prst B! B=rs A=abcde A! A=daec B! A!|prst,prstabcde,rsabcde,rsdaec
B%pst B! B%spq A%abcd B! m@8 B%rspqt A! B!|pst,spq,spqm,spqmabcd,rspmabcdqt
A%bcd A! A%e B%str n@- m@3 B! A!|bcd,bcd,bcdm,bcdmstr,emstr
B%pqrst B! m@6 m@4 m@3|pqrst,pqrstm,pqrsmt,pqrmst
B=tqp B! A=_/cdeb B=pqrst B! n@- A!|tqp,pqrst,pqrst,pqrstcdeb
B%pt B! B%prs n@2 m@0 n@4 B! B%pqst B! A=abde A!|pt,ptn,mptn,mptn,mprns,mpqnst,mpqnstabde
A=d/b A! n@2 B=pqrt B!|db,dbn,dbnpqrt
A%ab A! m@6 B=pqrs A%c A%abce n@- m@0 B! A!|ab,abm,abm,mab,mabpqrs,mabpqrsce
B=pqrst B! n@3 n@3 B=rst t@6 B! A?abc A! A=bad A! A=abcde A!|pqrst,pqrnst,pqrnst,pqrnst,rnst,rnst,rnstbad,rnstabcde
A=_/edb A! A=ec/b A! A=_/cb B=pst A=eabd/_ n@1 B! A!|edb,bec,bnec,bnecpst,nepstabd
A=ad/be A! m@- B=tpsrq m@1 m@8 A=a/c A! A~ B!|adbe,adbe,amdbe,adbem,amc,m,mtpsrq
A=ace A! B%rspqt A~ B%prt B%st B!|ace,_,st
A%badce A! n@6 m@2 A%adc A%abd B%pqs A! B!|badce,badcen,bamdcen,abmdn,abmdnpqs
B=qr/st B! A=ac m@5 B~ n@- m@0 A=beac A!|qrst,qrstm,m,m,m,mbeac
B=qrst B! A=ade n@6 A=ac A!|qrst,qrstn,qrstnac
B=pqrt B! B~ n@0 A%cdb A! A%edac A!|pqrt,_,n,ncdb,nedac
A=abe A! A=cedab B=rsqp m@7 A! A=eabc B! A!|abe,abem,cemdab,cemdabrsqp,emabrsqpc
B%pqst B! A=_/b A=b/c A! B%pqrst B%pqrst A=_/eb n@3 B! m@1 A!|pqst,pqstbc,pqsntbc,pqrnsbct,pmqrnsbct,pmqrnsteb
B=prt B! m@5 n@8 B=trqp m@4 m@4 A%beca A! m@- r> B!|prt,prtm,prtmn,prtnm,prtnm,prtnmbeca,prtnbeca,ptnbeca,tnbecarqp
B=pqst B! A=ace B?qs A=abde p@2 n@- m@8 A! A=dcae A! B!|pqst,qspt,qspt,qsptm,qsptmabde,qsptmdcae,mdcae
B=rtpsq B! n@- n@5 n@2 m@- m@3|rtpsq,rtpsq,rtpsqn,rtnpsq,rtnpsq,rtnmpsq
B?qrt B! B~ m@7|_,_,m
A%abce A! n@- n@3 B=srp B!|abce,abce,abcne,abcnesrp
B%prst B! n@7 n@2 m@- A=abce A! m@4|prst,prstn,prnst,prnst,prnstabce,prnsmtabce
B=tsrp B! m@2 m@-|tsrp,tsmrp,tsrp
A=ad A! B=rstqp B! B~ n@3 A=acde m@8 A!|ad,adrstqp,ad,adn,adnm,acdnme
A?dae A! m@6 A=ac A! A=ad A! B?tp A=bcd m@0 A! A=ad B! A!|_,m,mac,mad,mad,mbcd,mbcd,mad
B=tr B! m@- A%bcd n@0 B=srqp m@5 A! B!|tr,tr,ntr,ntrm,ntrmbcd,nsrmbcdqp
A=- A! B=- m@6 m@7 B! A~ B=pqr/s B!|_,m,m,m,m,mpqrs
B%tpsq B! B%pqrt m@8 A=bde A=- A! n@1 B~ n@-|tpsq,tpsqm,tpsqm,tnpsqm,nm,m
B=tr B! n@5 A=aecd m@5 B=st m@- A! B!|tr,trn,trnm,trn,trnaecd,stnaecd
B%prst B! n@2 A=a/cdb n@0 m@- m@- B%rsq m@- B! A! n@5|prst,prnst,nprst,nprst,nprst,nprst,nrsq,nrsqacdb,rsqacndb
A%abde A! n@- B=pqr/t B! A%dbcae b> B=rtp/_ A%abce B! A!|abde,abde,abdepqrt,adepqrt,adertp,acertp
A=ca A! B=pqrs B! A=cabed A! A=bce A!|ca,capqrs,capqrsbed,pqrsbce
A=ade A! A~ n@4|ade,_,n
A=dcaeb A! A=- n@8 B?qrst B! A=bde A!|dcaeb,dcaebn,dcaebn,bnde
B?qrs B! B=qrt n@2 B=pqrst A=dbce B=prst A! A=eacb A! B!|_,n,ndbce,neacb,neacbprst
A%ac A! B%pqr A%edac n@- n@1 m@6 A! B!|ac,ac,anc,ancm,endmac,endmacpqr
B=p/qs B! B?ptq A=dba/e B=_/qst A=db/a B~ m@- A!|pqs,_,_,dba
B=prq B! n@7 A=ade m@- A!|prq,prqn,prqn,prqnade
B=- B! A=- m@3 A! n@- m@2|_,m,m,m,m
B=pst B! n@6 B=qt B! n@1 B=pqrst B!|pst,pstn,qtn,qnt,pqnrst
B?rst B! A=cde/_ B=- n@1 B~ m@4 A!|_,n,n,nm,nmcde
A=ace A! B%qrst B! B%sr B! A=ade A! B%prst A~ B!|ace,aceqrst,acesr,adesr,sr,prst
B=pqr B! B=rsqt m@7 m@- A=ade m@5 B~ A!|pqr,pqrm,pqr,pqrm,m,made
B=- B! B?qt m@3 B~ n@5 n@0 m@6|_,m,m,mn,nm,nm
A%dab A! n@6 A%abcd A%bde B=qrst/_ A%ce n@2 B! A!|dab,dabn,danb,danbqrst,cenqrst
A=cb A! n@0 m@5 A=abde A! m@5|cb,ncb,ncbm,nabmde,nabdem
A=cdb A! n@5 m@3 A=cde B=- m@0 A=bcde B! A!|cdb,cdbn,cdbmn,mcdbn,mcdbn,mbncde
B=srt B! n@6 B=qst B~ m@4 n@4|srt,srtn,n,nm,mn
B=pqrt B! A=acde A! B=qpr B! B~ m@- A=_ A!|pqrt,pqrtacde,qpracde,acde,acde,_
B=_/qrt B! m@- B~ A=- A! m@2 A=ba/_ A!|qrt,qrt,_,_,m,mba
B=pst B! A=acd A! B~ A=acde A?abce n@8 A=cdab A! n@2|pst,pstacd,acd,acdn,cdnab,cdnab
A=- A! n@6 B=rqs A~ B!|_,n,n,nrqs
B=pqs/_ B! B=- B~ n@6|pqs,_,n
A=_/a A! A=ab/cd B%prt A! A=cd/e A=abd/_ A! B!|a,abcd,abd,abdprt
A%cd A! n@- m@2 n@- m@4 A%c A!|cd,cd,cdm,cdm,cdm,cm
B%tpqr B! B%ptqr A=ebad A! A~ B!|tpqr,tpqrebad,tpqr,ptqr
A%cad A! B=pqrst A%abde A%cab A! A~ B!|cad,cab,_,pqrst
B=qst B! m@1 B=- m@0 A%dba A! B!|qst,qmst,mqst,mqstdba,mdba
A=dbac A! n@2 A~ B%pqrt m@3 B! n@8|dbac,dbnac,n,nm,nmpqrt,mpqrtn
B=st B! A=bcde B=- A=abcde B! A!|st,_,abcde
A?a A! n@2 n@7 B%pr A~ n@4 n@1 B!|_,n,n,n,n,n,npr
B=pstqr B! B=pqt B! B=t n@1 t@2 A=dbc B! A! B=prst n@4 B!|pstqr,pqt,pnqt,pntq,nt,ntdbc,tdbcn,prstdbcn
A=e A! A=bdca B=t/qs m@0 m@8 B! B~ A!|e,me,em,emtqs,em,mbdca
A%bdcae A! n@- A%ecab n@5 A! A%bcea n@2 a> A! B?rs B!|bdcae,bdcae,bdcaen,ecabn,ecnab,ecnb,bcna,bcna
B=r B! n@4 B~ A%aeb n@3 m@8 A!|r,rn,n,n,nm,nmaeb
B%qt B! n@- A?ab B%qrs m@2 A! B! n@- B~ A=_/abcd A!|qt,qt,qtm,qtm,qrms,qrms,m,mabcd
B=pqst B! n@1 A=abde/_ n@3 B=qspr B~ A!|pqst,pnqst,pqsnt,n,nabde
B=pst B! A?edca B~ A! A~|pst,_,_,_
A=_/ebda A! A~ n@-|ebda,_,_
B%pqt B! m@2 n@- m@6 B~ n@-|pqt,pqmt,pqmt,pqtm,m,m
A=a/e A! m@1 m@- A~|ae,ame,ae,_
B=prst B! m@1 n@- B=st r@3 B=qrp B! B=qst n@7 m@0 B!|prst,pmrst,pmrst,pmsrt,mqrp,mqrpn,mqrpn,mqnst
B=pqrst B! m@6 B=pr t@0 p@7 A=abcde m@7 B! B=tp B! A!|pqrst,pqrstm,tpqrsm,tqrsmp,tqrspm,rpm,tpm,tpmabcde
A=edb A! B=_/st B! n@3 B=_/pqrst A~ m@0 B! B=s/_ B!|edb,edbst,edbnst,nst,mnst,mnpqrst,mns
A=- A! n@- A~|_,_,_
B=_/_ B! n@- A%aecbd n@2 m@- n@1 B~ A!|_,_,n,n,n,n,naecbd
B=q B! n@5 B=- m@8 B~ n@4 m@2 A=adeb A!|q,qn,qnm,nm,mn,nm,nmadeb
B=prs B! B=pqs n@3 B!|prs,prsn,pqsn
A=dab A! A=abce m@- m@- A~ B=qrt B!|dab,dab,dab,_,qrt
B?t B! B%qp B~ A%abcd n@6 n@3 A!|_,_,n,n,nabcd
B=- B! B=qrts m@7 m@- A%ec A%ce n@- A%bdea n@- B! A!|_,m,_,_,_,qrts,qrtsbdea
B=rt B! A%abcde m@2 m@7 A!|rt,rtm,rtm,rtmabcde
A=eadc A! m@3 A=dbae A~ m@8|eadc,eadmc,m,m
B%pqts B! n@- n@1 B%qrst A?ecd n@0 A! m@8 B! A~|pqts,pqts,pnqts,npqts,npqts,npqtsm,nqrstm,nqrstm
A=abc/de A! B=pq/rst A~ B! B=srq/p B=qt/prs B!|abcde,_,pqrst,qprst
A%abc A! m@0 B=ps n@3 A%abcde A! m@6 n@- m@- B! B=pqrt B!|abc,mabc,mabnc,mabncde,abncdem,abcdem,abcde,abcdeps,abcdepqrt
B?qrst B! A=bdcea A! B?srt A?abd B! B=rqp B! m@- B=tpqr n@3 A~ B!|_,bdcea,bdcea,bdcearqp,bdcearqp,bdcnearqp,nrqp,ntpqr
B%rt B! m@1 B%qrs A?ace n@8 A! B!|rt,rmt,rmtn,rmtn,qmrns
B=rst B! m@- B=pqst B~|rst,rst,_
B=q/rt B! A=ae B=_/pqr A! B! A~ B=q/rt B!|qrt,qrtae,pqrae,pqr,rqt
A%bca A! n@4 m@- A%ce m@3 B=stqr/_ n@- n@3 A! B!|bca,bcan,bcan,bcamn,bcam,bcanm,cenm,cenmstqr
A%cedba A! A%ecad A%ad n@0 d@8 B=trpsq A! m@3 n@- A%abe B! A!|cedba,ncedba,ncebad,nad,nadm,adm,admtrpsq,abmtrpsqe
A=eb A! m@- n@3 B%pr A=cde B! A=cbae m@8 A!|eb,eb,ebn,ebnpr,ebnprm,cbnprmae
A%bcde A! B%pqrst B! A~|bcde,bcdepqrst,pqrst
B=r B! A=eadc/b B=tpsrq n@4 A! m@7 B! A=_/abcde A!|r,rn,rneadcb,rneadcbm,tpsrneadcbmq,tpsrnabmqcde
A=cdb A! A=ac m@- B=pq/st m@1 n@1 B=_/s B! A!|cdb,cdb,cmdb,cnmdb,cnmdbs,acnms
B%tprs B! B%tqrp B%rtpqs m@5 B! m@- A=ba A=- m@5 A!|tprs,tprsm,rtpqms,rtpqs,rtpqsm,rtpqsm
A?bd A! A%abde n@3 A! B%rtsqp A%bcd n@- B%pqrs A! B!|_,n,nabde,abde,bcd,bcdpqrs
B=qrt B! A=ade A! B=rqpts B! B~ A=dabce A!|qrt,qrtade,rqptades,ade,dabce
A%dbace A! A%dbaec A! A%abcde A! m@- B%qs B!|dbace,dbaec,abcde,abcde,abcdeqs
A%abde A! m@- m@5 B%qrp B! A%caed A%abcde A! B%pqst p@7 B!|abde,abde,abdem,abdemqrp,abcdmqrpe,abcdmqrpe,abcdmpqset
B=srt B! B~ n@4 A=ebad A! A=acd A!|srt,_,n,nebad,nacd
B=pqt B! m@- m@4 m@2 m@4 B=rst t@1 B!|pqt,pqt,pqtm,pqmt,pqtm,ptqm,rstm
A=abce A! B%qrs B! A=abcde B%sqr A~ q> B!|abce,abceqrs,qrs,rs,qr
A=abe A! A=bcae n@7 A?ac B%t n@- e@7 m@5 A~ B!|abe,aben,abe,abe,abem,m,mt
A=_/cde A! n@2 m@0 n@5 B=tpsq A=bce/_ A=- A=e/db A! B!|cde,cdne,mcdne,mcden,mdneb,mdnebtpsq
B%rtps B! n@2 B%pqr B! B%t B?qs m@- B!|rtps,rtnps,pqnr,pqnr,n
A=bcead A! A=abd n@4 A! A=abcde m@0 m@0 A=acbd A!|bcead,bceand,anbd,manbd,manbd,mancbd
B=pq/st B! B=pqrst/_ B=p/qst B=stqp/_ B! B=pqst/_ B!|pqst,stqp,pqst
B%pr B! m@4 B%pqrst r> m@5 B! B%qst A%acde A! B!|pr,prm,pm,pm,pmrst,pmrstacde,qmtacde
B?srptq B! m@5 B=q/_ A%abcde m@- B! A!|_,m,_,q,qabcde
A=- A! A=eab/dc m@- B%rptsq A! B!|_,_,eabdc,eabdcrptsq
B=pqrst/_ B! A%bd A! B=qrs/_ B=qt/p A~ n@- B!|pqrst,pqrstbd,pqrst,pqrst,qtp
A=cabde A! B=pt A=db A! B! n@-|cabde,db,dbpt,dbpt
B=qts B! m@1 B=rst m@- B! B=stp B!|qts,qmts,qts,rst,stp
A?abce A! A=abde B%sq B! m@- B%qst A! B~ m@3|_,sq,sq,sqabde,abde,abdme
B=sqrt B! n@2 A%acd B=pqst B=- A%ad B! B=- n@2 B=p A! B!|sqrt,sqnrt,n,n,nad,nadp
A?c A! A~ B%stq B!|_,_,stq
A%eacd A! A%edc B=qt n@0 B?qtp A! B!|eacd,neacd,nedc,nedc
A=ad A! A=b A=c B=pqst A! m@- A=cbd A! B!|ad,c,c,cbd,cbdpqst
B=- B! B=pqst m@8 m@7 B~ n@2|_,m,m,m,mn
B=sqprt B! B=q A=ac/db A! B=tsq A=acde/_ B~ A!|sqprt,sqprtacdb,acdb,acde
B=prst B! m@4 A=_/ab B=tqs A! B!|prst,prstm,prstmab,tmabqs
A=bcd A! B?pqr n@3 m@1 A=dbae B! m@- A!|bcd,bcdn,bmcdn,bmcdn,bcdn,dnbae
A=abcde/_ A! B=rq A=cd/_ B! B?pqrt B! A!|abcde,abcderq,abcde,cd
A=ae A! B=pqrst A=abde n@8 B! B=pqstr n@3 a@3 A~ B!|ae,aen,aenpqrst,aepnqrst,epnaqrst,pnqrst,pnqstr
A=ade A! B%pqst m@2 m@6 A=ecdab A! B!|ade,adme,adem,emcdab,emcdabpqst
B=pqst B! B~ A%aec m@2 n@0 A!|pqst,_,m,nm,nmaec
A?be A! A%abcde A! A%cbae A~ n@5|_,abcde,_,n
A=_/abd A! A~ n@0 m@2 B?pqrst n@- B!|abd,_,n,nm,m,m
B?qsrpt B! B=tsr m@0 B~ A=beda n@- A! n@4 A=abcd A~|_,m,m,m,mbeda,mbedna,mn
A=ab/d A! n@- B=r/s B=pqrt/_ A=adb/e A! B!|abd,abd,adbe,adbepqrt
B=pqrt B! B=prst A=ab/c m@1 m@4 n@3 A! m@4 A=b/de B! A~ n@0|pqrt,pmqrt,pqrtm,pqrntm,pqrntmabc,pqrnmtabc,prnmstabc,prnmst,nprmst
A=abced A! m@1 B%qps B! m@3 B%pqt B!|abced,ambced,ambcedqps,abcmedqps,abcmedpqt
A%eb A! m@- B=prst A%abde B! A!|eb,eb,ebprst,abprstde
B=q/s B! B?pst B! B=t/r B!|qs,_,tr
B%pqst B! B%t A=eca n@7 B! A!|pqst,pqstn,tn,tneca
A=daeb A! A=ca m@8 B=sq A=abce m@7 B=prst B! B=qs A! B!|daeb,daebm,daebm,daebmprst,abmprstce,abmqsce
A=aedc/_ A! B%ps A=eca/b A! n@- m@4 A=aec/_ B%pqrst A! A=c/d m@- A! B!|aedc,ecab,ecab,ecabm,amec,aec,cd,cdpqrst
B=pr/t B! A%abce A! B~ n@3 A%bace A! A%cde A!|prt,prtabce,abce,abcne,bacne,cden
A=deb A! n@0 n@1 A=debc m@2 A!|deb,ndeb,dneb,dnmeb,dnmebc
B=rs/t B! A%eac B~ n@0 n@8 A!|rst,_,n,n,neac
B=qrst B! A?ace B=pqrt A%abc A! A%ceba A! m@2 n@5 A%abc n@- A! B!|qrst,qrstabc,qrstceba,qrmstceba,qrmstnceba,qrmstceba,qrmstabc,pqrmtabc
A%bcd A! A%cbeda B=pqt B! A! m@- B=spr B! m@2|bcd,bcdpqt,cbepqtda,cbepqtda,cbespdar,cbmespdar
B=qptrs B! A%ac B=stpq t@3 B~ n@8 m@3 A%acde n@6 A!|qptrs,qprts,_,n,nm,mn,mnacde
A=e/c A! n@5 A=abc/e A=ab/cd e@2 B=qstp B! A~ m@7 B~|ec,ecn,cne,cneqstp,nqstp,nqstpm,nm
A=abde A! n@4 n@- A=abde B=qsp B! A!|abde,abden,abde,abdeqsp,abdeqsp
B=qrst B! B=qt B! n@- B=- B=pqrst A=ebcd B! A!|qrst,qt,qt,pqrst,pqrstebcd
A=dcbae A! B%rt A=bcde B! a@6 B%pqrst t> n@- B%tpsq m@7 A! B!|dcbae,dcbaert,dcberta,dcbera,dcbera,dcberam,bcderm,bcdetmsq
B=prstq B! m@0 A=ade B=prst n@- A! n@1 B!|prstq,mprstq,mprstq,mprstqade,mnprstqade,mnprstade
A=edbc A! B=qrt n@1 m@4 A=bcd B! n@8 B~ b@3 A!|edbc,endbc,endbmc,endbmcqrt,edbmcqrtn,edbmcn,edmbcn,mbcnd
A=- A! A=cde m@- A!|_,_,cde
B=_/qs B! A%abce n@- A%ace A%bac A!|qs,qs,qsbac
B=st B! B~ n@- A%cd A! A%ed n@8 A!|st,_,_,cd,cdn,edn
B?prsq B! A=edb/_ A! A=e/b A! A=_/abce A!|_,edb,eb,abce
A=bcd A! A=- A=ad A~|bcd,_
A=abcde A! A=cea A! B=prt n@- A=be B=rst B! A!|abcde,cea,cea,cearst,berst
A=bde A! B%pqrt B! A=bde A! B%sr q@6 A=- m@- B! A!|bde,bdepqrt,bdepqrt,bdeprtq,bdeprtq,bdesr,sr
A=d/e A! B=t m@1 A=b/da n@- m@8 B! A!|de,dme,dme,dem,demt,mtbda
B%pr B! n@3 n@- m@2 n@6 m@7 B%sp B!|pr,prn,pr,prm,prmn,prnm,spnm
B%rqps B! B%st A=be/a B~ A!|rqps,_,bea
B=rsq B! A=_/dc m@0 B=prt n@- m@0 B! A! B=tprsq A=c/de n@6 A! B!|rsq,mrsq,mrsq,mrsq,mprt,mprtdc,mprtdcn,mprtdnce,mtdnceprsq
A=- A! B=pqst n@- A~ B!|_,_,_,pqst
A=_/abde A! A=dbec/a A! B=- B!|abde,adbec,adbec
A=abcde A! A=dae B=prstq n@- B! n@3 A!|abcde,abcde,abcdeprstq,abcndeprstq,ndaeprstq
A=ae/_ A! B%rps B! B%qr n@6 A=dba/ec n@0 B! A!|ae,aerps,aerpsn,naerps,naeqr,ndbaqrec
B=pr B! A=abd/e B=qsptr B! n@1 A! n@8 m@4 A=_/de n@1 B=qrps A=a/bd A! B!|pr,qsptr,qnsptr,qnsptrabde,qsptrabdne,qsptmrabdne,qnsptmrabde,qnsptmrabd,qnmrabdps
B%ps B! A=b/ce n@- A=bc/d A=b/eca B%rspt A=a/cedb B%qrst A! B! A~ B%qrst B!|ps,ps,psacedb,qracedbst,qrst,qrst
A%debca A! m@- A~ B%rst m@7 n@3 B!|debca,debca,_,m,mn,mnrst
B=qr B! A=acd B=qr A! m@6 n@7 m@- B=pqr A~ B!|qr,qracd,qracdm,qracdmn,qracdn,qrn,pqrn
B%srtq B! n@0 A=cde B%qst B%qrt A! B!|srtq,nsrtq,nsrtqcde,nqrtcde
A=d/cbe A! n@2 m@- m@4 B=s/qp m@1 A=ce/ad m@6 m@8 B! A!|dcbe,dcnbe,dcnbe,dcnbme,dmcnbe,dcnbem,dcnbem,dcnbemsqp,nmsqpcead
A=cdae A! m@2 m@3 n@7 m@8 A=bcde A!|cdae,cdmae,cdame,cdamen,cdaenm,bcdenm
B=qrts B! m@- A%abd B=pqrs B! A!|qrts,qrts,pqrs,pqrsabd
A=ce A! A=- A~ B%qst n@7 B!|ce,_,n,nqst
A=_/bdae A! B=qst A=- n@- n@- b@2 A~ m@- n@7 B!|bdae,bdae,bdae,dabe,_,_,n,nqst
A=da A! A=ade m@- A~|da,da,_
A%cbea A! B%pqrt B%pqrst A%badec m@- B! A!|cbea,cbea,cbeapqrst,badepqrstc
B=sptr B! B?pqr m@1 B=prqs A%acde B! A!|sptr,smptr,mprqs,mprqsacde
B%qsr B! n@- n@7 B%prt A=abcde/_ A! B%q s@4 B!|qsr,qsr,qsrn,qsrnabcde,qrnasbcde,qnabcde
A=bdc/_ A! B=spr/q m@5 A=_/de A! B! B=r/_ A=ed/b A~ n@2 B!|bdc,bdcm,mde,mdesprq,msprq,msnprq,mnr
A=abde A! A=abd B=pqrt n@6 A=ebac A! A=bde B! B~ m@- A!|abde,abden,enbac,enbacpqrt,enbac,enbac,nbde
A=abe/_ A! A=a/c B?pqrst m@2 m@1 A! B!|abe,abme,ambe,amc,amc
B=ps/t B! A=c/ad n@0 n@7 m@2 B~ A!|pst,npst,pstn,psmtn,mn,mncad
B%rtsp B! B%pqrs m@2 n@- B~ n@2|rtsp,rtmsp,rtmsp,m,mn
B=rqpt B! B=pqrst n@8 B=pqrst B=prt m@1 B! A?acde n@7 B~ A!|rqpt,rqptn,rmqptn,mprtn,mprtn,mn,mn
B=pqt B! n@8 B=sprq p@7 B=- n@8 B~|pqt,pqtn,qtnp,qtpn,n
A%cadb A! n@6 A%bce n@5 d@3 n@8 A!|cadb,cadbn,cadbn,cabdn,cabdn,bcen
B?rt B! B%rqs A=bca/e A! B!|_,bcae,bcaerqs
A=bcde A! n@8 n@5 m@- B=q B!|bcde,bcden,bcden,bcden,bcdenq
B%qprt B! B%t B! n@8 A=_/ceda A!|qprt,t,tn,tnceda
B=- B! A%ceba m@- n@- A! B~ A%abd A!|_,_,_,ceba,ceba,abd
B=qs/t B! n@2 B=prs/t B! A=abce m@5 A! A~ B=q/ptsr B~|qst,qsnt,prsnt,prsntm,prsntmabce,prsntm,nm
B=pqrst B! n@- A=cdeb B=ptsq B! B=qrst n@3 B! A!|pqrst,pqrst,ptsq,ptsnq,nqrst,nqrstcdeb
A=ace A! m@1 m@4 B%qrtps B%rtpqs B%rpts A=cdbea B! B~ A!|ace,amce,acem,acemrpts,acem,cdbema
B=pqrt B! B=rst A%adbe n@- A! B!|pqrt,pqrt,pqrtadbe,rstadbe
B%qrs B! n@7 m@8 B%tqsp A=ab/cd m@0 B%rs B%p B! n@5 B~ A!|qrs,qrsn,qrsnm,mqrsn,mpn,mpn,mn,mnabcd
A=a/_ A! A~ n@- n@1 B%pqr B!|a,_,_,n,npqr
B=_/spq B! n@0 m@5 A=a A! A=beda B=p/qr A! B!|spq,nspq,nspqm,nspqma,nspqmbeda,nqmbedapr
B?pqrst B! B~ A=acd m@3 n@1 A!|_,_,m,mn,mnacd
B?ps B! B=qs B=pqt B?rst B! A%cde m@8 A!|_,_,m,mcde
B?prst B! B~ n@2 n@3 A=cde A!|_,_,n,n,ncde
A%d A! B=- n@3 B! m@6 A%abcd B~ A!|d,dn,dn,dnm,dnm,anmbcd
B=trqs B! m@5 A=abcd B=pqrt n@- A! A=acde A=ab A=acde A=de d@2 n@8 A! B!|trqs,trqsm,trqsm,trqsmabcd,trdqsmabc,trdqsmabnc,trdqsmne,dpqmnert
A=ace A! m@2 m@- m@2 A=abcde B%pqrst A! B!|ace,acme,ace,acme,abcmde,abcmdepqrst
B=- B! B=prq/_ n@3 A=aedc n@- n@7 A! B!|_,n,_,n,naedc,naedcprq
A=abd/_ A! m@5 n@- n@4 m@-|abd,abdm,abdm,abdmn,abdn
A=ade A! A=ac B=p/rt A~ m@- m@3 B!|ade,_,_,m,mprt
B=r/t B! A=cde B=p/qrt B! A! m@1 B~ A~|rt,qrtp,qrtpcde,qmrtpcde,mcde,m
B=prs B! n@4 A=- B=qrs B=qstp n@8 m@7 B! A!|prs,prsn,prsn,prsnm,qsnmtp,qsnmtp
A=abce A! A=ae m@0 m@- c@5 B%pqrts B%trs m@2 n@- e> B! A!|abce,mabce,abce,abec,abmec,abmec,abmc,abmctrs,amtrs
B%trs B! B%prst B! m@7 m@- B~|trs,prst,prstm,prst,_
A%baec A! B=qtps A~ n@- m@6 B!|baec,_,_,m,mqtps
B=st B! A=bce A=cda B=pqt B! A!|st,pqt,pqtcda
B=pqst B! B=- m@8 n@- n@4 B~|pqst,pqstm,pqstm,pqstnm,nm
B=prst B! B=st m@4 m@0 B! m@- n@5|prst,prstm,mprst,mst,st,stn
B?tqpsr B! B~ m@6 n@- A=abde/_ A!|_,_,m,m,mabde
A%abe A! n@3 n@3 B=qrst B!|abe,aben,aben,abenqrst
A=becd A! A=bcde m@- m@8 B=pq/st B! d> n@2 B~ A! A=edcb A!|becd,becd,becdm,becdmpqst,becmpqst,bencmpqst,bencm,bncme,nmedcb
B=prqs B! B=qsrp A=_/ace n@1 A=_/d B~ A!|prqs,pnrqs,n,nd
A=d A! n@5 n@4 B=rq n@6 A=acd B! A!|d,dn,dn,dn,dnrq,acdnrq
B=- B! B~ n@3 n@- A=c/de A! A~|_,_,n,_,cde,_
A=acde A! A=cbe n@1 m@- A=ce n@6 A! m@6|acde,ancde,ancde,acden,cen,cenm
A=abcde/_ A! B=rtpq A=de/_ A~ m@3 m@4 B!|abcde,_,m,m,mrtpq
A?dcba A! A?edc m@3 A! A%eba A~ n@- B%qs B! B%pqrs B!|_,m,m,m,m,mqs,mpqrs
B%p B! n@2 B%rpq A=cad B! m@8 n@1 A!|p,pn,rnpq,rnpqm,rnpqm,rnpqmcad
B=qtsrp B! n@- m@-|qtsrp,qtsrp,qtsrp
A=acde A! A?ace B=qst A! n@7 A=ae m@3 B! A!|acde,_,n,nm,nmqst,nmqstae
B=_/r B! A=bce B=pq/r B! A=abcd A?ace A!|r,rpq,rpq
B=pqs B! A=a B=tsr A! A=- A! B~|pqs,pqsa,pqs,_
B=sptqr B! B?qpts A=- A! B=- A=_/ec B! A! B=trpq m@- A=c/_ B! A!|sptqr,sptqr,_,ec,ec,ectrpq,trpqc
B=s/pqr B! A%abde A! n@5 m@6|spqr,spqrabde,spqranbde,spqranmbde
B=r/t B! B=rps/qt A%bcde A%bcde B! A!|rt,rqtps,rqtpsbcde
A=_/dcb A! B=r/p B! B=rq/t n@0 A=cbea/d A! B!|dcb,dcbrp,ndcbrp,ndrpcbea,ndrcbeaqt
B=_/qs B! B=t/q A=ac A=aebd m@8 A! n@- A=ae A! B~|qs,qsm,qsmaebd,qsmaebd,qsmae,mae
B=tqp B! B=qt p@7 B~ n@5 n@0 n@-|tqp,tqp,_,n,n,_
B=rqps B! n@1 A=bcaed A! B~ A=cbad m@1 A! A=abce A!|rqps,rnqps,rnqpsbcaed,nbcaed,nmbcaed,nmcbad,nmabce
B%r B! B%pqr B~ m@4 n@- A=- A!|r,_,m,m,m
B=str B! n@4 B=- B?pq A=a/d A! B!|str,strn,strnad,nad
A=ae A! B=qsrt/_ B=ps/_ B?qst B! n@8 n@0|ae,ae,aen,nae
B=qt/_ B! n@6 B=spt/_ n@7 B~|qt,qtn,qtn,n
A=deb/_ A! A=a/bde A~ B=- B!|deb,_,_
B=pqrst B! A=becad A=abc B=qps m@7 B~ n@6 A=ecdba A! A=acde A!|pqrst,pqrstm,m,mn,mnecdba,mnacde
B=pqs B! B=prt B=q n@0 A=_/edbca B=rpqst B! B=ptq A! B!|pqs,npqs,nrpqst,nrpqstedbca,nptedbcaq
A=abcde A! B%tsqpr B! A=cabde B%pqt n@2 A! B!|abcde,abcdetsqpr,abncdetsqpr,ncabdetsqpr,ncabdepqt
B?tqsp B! B~ A%ab m@0 A%cadb A!|_,_,m,mcadb
A=abce A! A=cde A! m@5 B?q B=qrst A~ B! B=pt B!|abce,cde,cdem,m,mqrst,mpt
A=acde A! m@6 A=- B=qtrp n@- B! A!|acde,acdem,acdem,acdemqtrp,mqtrp
A=ace A! A=abcde B=rst A=abde m@6 B! B=pqrst A?eda A~ B!|ace,acem,acemrst,mrst,mpqrst
B=s/t B! A=ade A=abce B=rtq/s B! B=r/qps B=_/pqrs A! B!|st,rtqs,rtqsabce,pqrsabce
B%pqrst B! m@3 A?abd n@- n@8 A=d/bc A! B?rt B%tsqpr A=b/cd s> B! A!|pqrst,pqrmst,pqrmst,pqrmstn,pqrmstndbc,pqrmtndbc,tsqmrndbc,tsqmrncbd
B=q/tr B! n@6 n@8 A%ecda B=ptq/_ B=p/rst A! A%dae m@- B! A!|qtr,qtrn,qtrn,qtrnecda,qtrnecda,rnecdapst,rndaepst
B?str B! m@5 A=abe A! A=ebd m@7 B=rtp n@- A! A=bd m@6 A! B!|_,m,mabe,abem,abem,embd,ebdm,bdm,bdmrtp
B=prs B! m@5 B=qtpr n@5 m@- m@2 A=cd/ae A! B!|prs,prsm,prsmn,prsn,prmsn,prmsncdae,qtprmncdae
B=pqsr B! A%dce A! B=pt B!|pqsr,pqsrdce,pdcet
A=bde A! A~ m@-|bde,_,_
B=prst B! n@3 n@4 m@5 B=pr A=ade n@- A! B!|prst,prsnt,prstn,prstnm,prstm,prstmade,prmade
B=prt B! m@0 B=qs A=abe A! B!|prt,mprt,mprtabe,mabeqs
A%dce A! A%dceb A%ebc d@8 A!|dce,ced,bce
B?pqrt B! B=tsprq B~ A=ae A!|_,_,ae
A%ae A! n@- B=pqrst B=pqs B!|ae,ae,aepqs
B%qsr B! m@- B%pqst B%p A=dacb A! B!|qsr,qsr,qsrdacb,pdacb
A=abcde A! A=bcde A~ m@- B=- B?qst B!|abcde,_,_,_
A=bcde A! n@8 B%sprt B%rst m@- A=bdc A! n@7 B!|bcde,bcden,bcden,bdnc,bdcn,bdcnrst
A%abcde A! m@2 n@4 A%edab A~|abcde,abmcde,abmcnde,mn
A=_/bde A! B=qrst B! B=st B!|bde,bdeqrst,bdest
A=- A! B=rst B! A=baec m@- B=prs B! A!|_,rst,rst,prs,prsbaec
B?qtrps B! A=- B=qt B=tsrp B! A=cde/_ m@- B=pqrst A! B!|_,tsrp,tsrp,tsrpcde,pcdeqrst
B=prs B! B?pst A=- n@6 B=prt A! m@8 B! A=ec/bda A! n@3 m@3|prs,prsn,prsn,prsnm,prnmt,prnmtecbda,prmntecbda,prnmtecbda
B=pst B! m@- B=pqrs B! B=tsp B!|pst,pst,pqrs,tsp
A=b/e A! B=pqrst A=- B! B=pqts B! A!|be,bepqrst,bepqts,pqts
B%pqrs B! B%sp A=- B! A!|pqrs,sp,sp
B%tpqr B! A=dbea n@1 n@6 n@5 B%prs A! B!|tpqr,tnpqr,tpqrn,tpqrn,tpqrndbea,prsndbea
A=abcd A! A=bcdea B=pqrs A! A=cbaed B! A!|abcd,bcdea,bcdeapqrs,cbapqrsed
B%pqrst B! A=bcd A! A=abde B~ A! A=aedb A=cd n@6 m@7 A=abcd A!|pqrst,pqrstbcd,bcd,abde,abden,abdenm,abcdnm
A=abcde A! B%sqrt m@5 n@8 n@2 n@3 B!|abcde,abcdem,abcdemn,abncdem,abcndem,abcndemsqrt
A%bcde A! A%ce A! A~ n@- B%rs n@3 m@- n@4 B!|bcde,ce,_,_,n,n,n,nrs
A=be A! A=bcde B=sqr b@6 B! A!|be,eb,ebsqr,cdebsqr
B%trp B! n@7 B%qt B! A=bc/_ A! A=_/abcde B%ps B! m@0 m@8 c@5 A!|trp,trpn,qtn,qtnbc,psnbc,mpsnbc,psnbcm,psnbmc,psnmabcde
A=edba A! A=ade m@4 A! B=tpsq A=bce A~ B! B=pq B!|edba,edbam,amde,m,mtpsq,mpq
A=bce A! m@6 A=acbde m@8 A! n@1|bce,bcem,bcem,acbdem,ancbdem
B=- B! n@- B=tqrs A=abe n@- A! A=bcd B! A!|_,_,_,abe,abetqrs,btqrscd
B%prst B! m@3 B~ m@3 n@-|prst,prsmt,m,m,m
B%qsp B! B%tqs B! B%st m@- B! n@1 A=de A!|qsp,tqs,tqs,st,snt,sntde
A%ebca A! m@0 n@3 A%decb m@5 B=pqst A! B!|ebca,mebca,mebnca,ebncam,dencbm,dencbmpqst
A=abce A! A~ n@7 B%pqrs B!|abce,_,n,npqrs
A=abcde A! B=sq B! A=abcd B=- B~ A=eadb A!|abcde,abcdesq,abcde,eadb
A%ceba A! A%cdab B%prts n@- A~ B!|ceba,ceba,_,prts
B=psr B! m@1 B?tqsr B! A=- A!|psr,pmsr,m,m
B=pqs B! B~|pqs,_
B=qstr B! B=rpts B=rqtp A=cb A! B!|qstr,qstrcb,rcbqtp
B=sqtr B! A=abce A! A=abd B~ A! m@4 A=abcde A!|sqtr,sqtrabce,abce,abd,abdm,abcdme
B=qptr B! A=- A=bda A! B=sqpr B!|qptr,qptrbda,sqprbda
B=s B! n@0 B~ A=- A=bcd/_ A!|s,ns,n,nbcd
A%dcae A! A%bcde B%pqrst B! B%pqrs n@4 A%eda p> n@6 m@0 B! A!|dcae,dcaepqrst,dcaenpqrst,dcaenqrst,dcaeqrnst,mdcaeqrnst,mdcaeqrns,medaqrns
B=- B! m@2 B~ m@1 A=a m@- A! n@2 A~|_,m,m,m,_,a,an,n
B?psrtq B! m@2 m@3 A=acde B=qstr/_ n@8 m@5 n@- m@2 B~ n@4 A!|_,m,m,mn,nm,m,m,m,mn,mnacde
B%prst B! n@- B%pt B! B?rtp A=edbc m@0 A=ab n@- A! B!|prst,prst,pt,mpt,mpt,mptab,mab
A=ceab A! B%prs B?pqst B! B%qrs B~ m@8|ceab,ceab,ceab,ceabm
A%bedc A! m@2 A%abcd m@- B=tp B! A!|bedc,bemdc,bedc,bedctp,abcdtp
B=pqr/st B! A=bd B=pr/s A! B! A?bade A! A=ade B=pstrq/_ B! B?pqs B! A!|pqrst,pqrstbd,prsbd,prs,pstrq,_,ade
A=debc A! n@6 A=abde B=qpt n@8 B! A!|debc,debcn,debcn,debcnqpt,abnqptde
B=- B! n@- m@5 n@- n@1 A%ce B=prs B=ptsr n@6 B! A!|_,_,m,m,mn,mn,mnptsr,mnptsrce
A=ce/_ A! A=_/abe A=_/bedca A! n@1 n@6 B=qr/t B!|ce,bedca,bnedca,bedcan,bedcanqrt
A=cd A! A=acde m@6 n@7 n@4 B=pqr n@1 n@7 B=prtq A=abe A=ca A~ B!|cd,cdm,cdmn,cdmn,cndm,cdmn,mn,mnprtq
A%ce A! n@5 A%bc B=prq/_ B?qrt A%bcde B=_/pqr B! A%cd A!|ce,cen,cenpqr,cdnpqr
A=bda A! A=abcde A! A=dec e@2 A!|bda,abcde,abecd,edc
B=pqs/t B! A=ac/de n@7 B=qr/st n@- B?trps B! A! m@3 A=ab/cd A=ecb/_ B~ A!|pqst,pqstn,pqst,_,acde,acdme,acdme,ecmb
A=ab/c A! A=_/ace A! B=rqs m@- m@5 A?ce B! A!|abc,ace,ace,acem,acemrqs,mrqs
B=qst/_ B! m@5 B?qrsp A=- A! A=_/bde B! A!|qst,qstm,qstm,m,mbde
B%pqrs B! A%edc n@0 m@- B%pqrst A! B%tsp n@4 B! A%bda A%abcd A!|pqrs,npqrs,npqrs,npqrsedc,pqrsnedc,tspnedc,tspnabcd
B=prst B! A=- A=ec A! B~ A=edac A! A?decb A~|prst,prstec,ec,edac,_
B=rqt B! B=pqrt A?bcd A! B!|rqt,rqt,pqrt
A=- A! A=b/de B=pqr B?pqrs B! B=qrs m@- m@- B=ps B! A!|_,_,_,_,ps,psbde
B%qrpst B! B%srt A=bcde m@6 B! B%qrtp B! A!|qrpst,qrpstm,srtm,qrtmp,qrtmpbcde
A=bce A! m@5 m@2 B=qs/_ B!|bce,bcem,bcme,bcmeqs
A=cbae A! m@5 B%qrt B! B%pq n@8 q> n@2 B!|cbae,cbaem,cbaemqrt,cbaemqrtn,cbaemrtn,cbnaemrt,cbnaemq
B=qp/r B! A%dac A! A%cbe n@6 B=pqs/_ B! A!|qpr,qprdac,qprdacn,pdacnqs,pcbenqs
A=ab/cde A! A=_/ace B%tspqr A! B!|abcde,ace,acetspqr
B%prst B! A=ebca B~ A! A=eacd A!|prst,_,ebca,eacd
A%bcde A! n@3 A%dbea B=sprtq A! B!|bcde,bcdne,dbena,dbenasprtq
A=- A! A=ace m@0 n@4 A! A=ade m@7 A!|_,m,mn,mnace,nacem,nadem
B=tpqs B! B~ A%bead A!|tpqs,_,bead
A=acde A! n@4 A=- d> A=dab c@4 A!|acde,acden,acen,aenc,nab
B%prt B! m@4 B%prq A=a/de A=d/eca B! A!|prt,prtm,prqm,prqmdeca
A=cdeab A! B=ptq A=- A! A~ n@- B!|cdeab,_,_,_,ptq
A=- A! m@3 B%t B! A~ B%tpqs B!|_,m,mt,mt,mtpqs
B%prtqs B! m@4 B%rtq B!|prtqs,prtqms,rtqm
B%rqt B! n@8 B%sptq B%trqs A=debc B?pqrs B%rptq B%psq m@2 B! A!|rqt,rqtn,rqmtn,psmqn,psmqndebc
B=qrtps B! B~ n@2 m@5 A%ace A!|qrtps,_,n,nm,nmace
B%rst B! B%pt n@6 n@3 B!|rst,rstn,rstn,ptn
A%abc A! B=pqrs B! A%deb A! B=ptq A~ m@3 B!|abc,abcpqrs,debpqrs,pqrs,pqrms,ptqm
A=baec A! A~ B=rtq B!|baec,_,rtq
A=a/cde A! B=qst B=pqrst A~ n@1 B!|acde,_,n,npqrst
A=e/_ A! m@1 A=a/bc m@6 B%rqs A! A=_/bce A! B!|e,em,em,mabc,mbce,mbcerqs
A?abe A! A=abce m@7 A! n@6|_,m,mabce,mabcen
A=abce A! A=aedb B=q e@5 A! n@- A=edca B! A!|abce,abce,aedb,aedb,aedbq,edqca
A=dabe A! A~ n@- n@3|dabe,_,_,n
B=rst B! n@2 B~|rst,rsnt,n
A=bdc A! A=adb B%pqrst A=be A! B!|bdc,be,bepqrst
A=beac A! A=abde n@- B=pt n@8 A~ B! n@3 B=rp B!|beac,beac,beacn,n,npt,ptn,rpn
A=bde A! B%pst m@- n@- m@- m@6 B!|bde,bde,bde,bde,bdem,bdempst
A=abce A! B=pqrt B! A=bad B=prt B! a@0 A!|abce,abcepqrt,abceprt,abceprt,bprtad
B=- B! A%abce n@4 n@1 n@8 m@2 B~ m@- A!|_,n,n,n,nm,nm,n,nabce
A=abcde A! A=acde A! B=pqt B=- B! n@1 A=acde A!|abcde,acde,acde,ancde,ancde
B=p B! B~ A=ae m@8 A!|p,_,m,mae
A=ebac/d A! B%pts A=ec/ad B! B%tprqs m@- B~ A! A=a/de A=de/c A!|ebacd,ebacdpts,ebacdpts,ebacd,ecad,dec
B?rqp B! m@5 n@2 n@5 A%cdaeb A!|_,m,mn,mn,mncdaeb
B%t B! n@- A%abcde B%pqrs n@1 A%edbc m@3 B! A!|t,t,tn,tnm,pnmqrs,pnmqrsedbc
B=q/st B! m@7 A?abcde A! B?sr B=pq/rs A=c/_ B! A!|qst,qstm,qstm,pqrsm,pqrsmc
A=- A! B=s/p m@- n@3 n@1 B! A~|_,_,n,n,nsp,nsp
A=be A! B=rst B! B=pqst n@7 A~ B=qrst B!|be,berst,berstn,rstn,qrstn
A=abce A! A=abce b> m@8 A! n@6 B=qps n@3 B!|abce,ace,acem,acem,acemn,acenm,acenmqps
A=a/bce A! n@8 B%pqrt A~ B!|abce,abcen,n,npqrt
B=- B! m@2 m@2 B~ m@- m@0 A=ae n@0 A!|_,m,m,m,_,m,nm,nmae
A%abcd A! A~ B%sqtrp n@4 B! n@1|abcd,_,n,nsqtrp,snqtrp
A=abcd A! m@- m@4 A=abce A! m@6 n@- B=trpsq m@7 B!|abcd,abcd,abcdm,abcme,abcem,abcem,abcem,abcemtrpsq
A%acde A! m@6 B%qrs B! A%bcd A!|acde,acdem,acdemqrs,bcdmqrs
A%dbe A! m@- B%qrs B! n@7 A%abcd A!|dbe,dbe,dbeqrs,dbeqrsn,abcqrsnd
B=qpsrt B! n@8 B?pqrt A%d A! B!|qpsrt,qpsrtn,qpsrtnd,nd
A=cadb A! n@6 B%qrt A=abcde A=becda B! A=abde B?rs m@6 B! A!|cadb,cadbn,cadbnqrt,cadbnqmrt,cadbnm,abnmde
B%pqs B! B%qrst m@1 A=ade B! A=badc A!|pqs,pmqs,qmrst,qmrstbadc
A=cab/de A! n@3 B=r m@3 m@8 A=acd/e B! A!|cabde,cabnde,cabmnde,cabndem,cabndemr,anemrcd
A=be A! A~ n@4 m@- n@- m@7 B=tpq B!|be,_,n,n,_,m,mtpq
B=qrt B! B=- n@0 A=ed A! B!|qrt,nqrt,nqrted,ned
B%prst B! n@2 m@8 B%sq A=bdea B! n@- B%pst B! A!|prst,prnst,prnstm,sqnm,sqm,psmt,psmtbdea
A=cd/e A! B=pq/t B! n@1 n@8 A=be/_ A! B=_/ps B!|cde,cdepqt,cndepqt,cdepqtn,pqtnbe,nbeps
B=pq/r B! A%edac A! A%cbe n@1 B=_/tprq A~ m@3 B! B=tqpr/_ B!|pqr,pqredac,pnqredac,pnqr,pnqmr,nmtprq,nmtqpr
B=pqst B! A=ade A! B=rt A?cdba d@4 A=ecd A! B!|pqst,pqstade,pqstdae,pqstecd,rtecd
A%abcde A! A~ B%pqrst B!|abcde,_,pqrst
B%tp B! n@1 A=ace m@6 A! m@0 B%tsq B!|tp,tnp,tnpm,tnpmace,mtnpace,mtnsaceq
B=qp B! B~ A=_/ecab m@2 A=- m@2 A!|qp,_,m,m,m
A=_/abcde A! m@6 A=- B=_/ptr A~ B! n@- m@1 n@- B=qrst/_ B!|abcde,abcdem,m,mptr,mptr,pmtr,pmtr,mqrst
B=qrst B! A=bc/d A! m@2 n@8 A=_/bce B=tprs A=_/cdaeb B! A!|qrst,qrstbcd,qrmstbcd,qrmstbcdn,mtbcdnprs,mtcdnprsaeb
A%bade A! A%bdae A~ B=rqps B=prs B!|bade,_,prs
A=b/de A! m@1 B=p/sr A=a/ebc n@- B! n@2 B=rst/_ n@5 m@- A! B!|bde,bmde,bmde,bmdepsr,bmndepsr,bmdepnsr,bdepnsr,epnsrabc,enabcrst
B=ptqrs B! B=- n@- A%abdec n@4 A! r> B=rst A%bca B! A!|ptqrs,ptqrs,ptqrns,ptqrnsabdec,ptqnsabdec,nsabdect,nsbcat
A%abcd A! n@7 A%ba B?pts A! A%db B! n@8 A!|abcd,abcdn,ban,ban,ban,dbn
A=bcde/_ A! B=p/qst A=e/a n@7 A=abe/cd B! B~ A!|bcde,bcden,bcdenpqst,bcden,abencd
B=tsprq B! A=abcde A! n@7 A=- n@7 B=prs A=abce A! B!|tsprq,tsprqabcde,tsprqabncde,tsprqabncde,tsprqabnce,prabnces
B%pqrst B! B%pqst B! n@- B%sqpt B! B%qst m@7 A=abcde n@- B! A!|pqrst,pqst,pqst,sqpt,sqptm,sqptm,qstm,qstmabcde
A=a/bcde A! A=ae/_ B%qpsrt A! n@- n@2 B!|abcde,ae,ae,aen,aenqpsrt
B=trs B! A=e/ad B=qr A! B!|trs,trsead,qread
B=- B! n@- m@4 B?pqsr B! B=qr B!|_,_,m,m,mqr
A%abcde A! B%qrst A~ n@6 n@3 m@3 n@8 B!|abcde,_,n,n,nm,mn,mnqrst
A=cedab A! A=bc B=_/qrst m@5 B! d@4 n@5 m@1 A~|cedab,cedabm,cedabmqrst,ceabdmqrst,ceabdnmqrst,cmeabdnqrst,mnqrst
A=bacd A! B?st m@0 B! n@- A~ B=qsprt/_ B! B=rptq/s B!|bacd,mbacd,mbacd,mbacd,m,mqsprt,mrptqs
A=- A! A=bcd A! B%srqtp B%qpt A=abcde c@5 A! B!|_,bcd,bdc,abdce,abdceqpt
A%ca A! m@8 A%dca A! n@2 m@1 A%abce A! A%bac B=pst A! B!|ca,cam,dcma,dcnma,dmcna,ambnce,bmanc,bmancpst
A=dea A! A=- B%qrst n@4 m@- n@4 B! A!|dea,dean,dean,dean,deanqrst,nqrst
A=acde A! B=psr/_ A=abcd B! B=_/qrt A=cbae B~ A=- A~|acde,acdepsr,acde,_
B=prst B! B=qrt m@- A%abce A%abce B=pqrst m@7 A! B! A%acbe A!|prst,prst,prstm,prstmabce,pqrstmabce,pqrstmacbe
A=abcde A! B=pqrst B=qr m@3 m@8 B! m@4|abcde,abcmde,abcdem,abcdemqr,abcdmeqr
A%ace A! A%bcde n@0 A! A%adc n@5 n@- B%r B! B%qtp A! B!|ace,nace,nbcde,bcden,bcde,bcder,adcr,adcqtp
A=de A! A=cb B=rsqp B=pqrst A! m@5 A~ B! B=spqt B!|de,cb,cbm,m,mpqrst,mspqt
A%bde A! m@4 n@2 A%bcde B=qp B! n@- A!|bde,bdem,bdnem,bdnemqp,bdemqp,bcdmqpe
B=rst B! m@8 A%abc B=qst B! n@6 B~ m@8 m@- A! A%acde A!|rst,rstm,qstm,qstmn,mn,nm,n,nabc,nacde
A=_/abc A! A~ B=pqrst B!|abc,_,pqrst
B=- B! B=pqst A=- A! A~ B!|_,_,_,pqst
A=ade A! A=ae B?sqt A! B=st A=bc A! B!|ade,ae,bc,bcst
A=dbe/_ A! A=bcd/e B%qr n@8 n@5 B! B%ps A! A=be/d B%tpqrs B! B~ A!|dbe,dben,dben,dbenqr,bnqrcde,bntpcdeqrs,bncde,bned
B=pqrst B! B=pqs A=_/abd B=pqrst B! A?ced A! A=_/bae A!|pqrst,pqrst,pqrst,pqrstbae
A=bcde A! m@- B=tsr B=tq B! A=bce m@2 m@3 B~ A~|bcde,bcde,bcdetq,bcmdetq,bcdmetq,bcdme,m
B%rst B! A=abc B%pst A! B! m@3 B%srptq n@4 B!|rst,rstabc,pstabc,pstmabc,pstmnabc,srpmnabctq
A=ea/b A! n@3 A=abc/_ m@7 B=srqt B! A=_/adec A!|eab,eabn,eabnm,eabnmsrqt,nmsrqtadec
B=tsp B! n@- B=pt A=abde B~ n@4 m@0 A!|tsp,tsp,_,n,mn,mnabde
B=pqrt B! B=prst n@3 m@4 m@- B!|pqrt,pqrnt,pqrnmt,pqrnt,prnst
B=pqst B! B=pqrst A%abc n@2 B! A!|pqst,pqnst,pqnrst,pqnrstabc
A%eba A! A~ n@1 n@0|eba,_,n,n
B=prtq B! B=stqr B=rpts m@5 B! B=rpt B!|prtq,prtqm,rptms,rptm
A=- A! A=cd A! m@- B=pqst B!|_,cd,cd,cdpqst
A=cba/de A! B=pqt B! B=tsq A=b/ca B! A!|cbade,cbadepqt,cbadetsq,btsqca
B=pqrt B! m@5 A=bde B=pqrs m@- q> A! B!|pqrt,pqrtm,pqrt,prt,prtbde,prbdes
A=bcd A! A=acd B=rqpts A=ceba B! A!|bcd,bcdrqpts,crqptseba
A=de/_ A! B=qpr A=b/cde B! A! B~|de,deqpr,qprbcde,bcde
B=qsptr B! A=ad/_ B=pqrt n@3 B! A=ab/cde n@7 A! B=- B=qrt B!|qsptr,qspntr,pnqrt,pqrtn,pqrtnabcde,qrtnabcde
B=pqs/t B! B=ptqr/_ A=a/e m@2 n@4 B! A!|pqst,pqmst,pqmsnt,ptqmnr,ptqmnrae
B=ps B! A%bde B=qr m@- B=rspq m@2 B! m@0 n@- n@2 A!|ps,ps,psm,rsmpq,mrspq,mrspq,mrnspq,mrnspqbde
A=e/adbc A! A=_/cde B=qst A! n@2 B!|eadbc,cde,cdne,cdneqst
A=abcde A! m@- B=tqrp n@- B!|abcde,abcde,abcde,abcdetqrp
A=adc A! A=dca n@7 A! A=ce A=bd A~ B%s m@- B!|adc,adcn,dcna,n,n,ns
B=ptr B! B?pt n@- m@1 B~ A=bc/e A!|ptr,ptr,pmtr,m,mbce
A=b A! m@7 A=aec A?bdea A! A~|b,bm,m,m
B=pq B! A=acde B=- B~ A! m@0|pq,_,acde,macde
B%qps B! A=d/e B%sqr m@5 B%prt A! B!|qps,qpsm,qpsmde,prtmde
B=p/qrs B! A=- n@- B?rpt A! B! B=p/rs A=ebca A! B!|pqrs,pqrs,pqrs,_,ebca,ebcaprs
A=cba A! B=qpt A=abcd B=srqt B! B=qtpsr A! B=strp m@- B! n@6|cba,cbasrqt,asrqtbcd,asrqtbcd,astbcdrp,astbcdnrp
B=sp/r B! B=sq/pt B! B=qp/s B=p/q m@8 B!|spr,sqpt,sqptm,mpq
B=rpqs B! B=q A=- B! A! B=pqst B! B=qpt B!|rpqs,q,q,pqst,qpt
A=bed A! n@8 m@5 n@1 B=spq B! B=qrt n@- B~ m@8 n@1|bed,bedn,bednm,bnedm,bnedmspq,bedmspq,bedm,bedm,bnedm
A=ecad A! B%pst B! B%pt B! B%pst n@- m@7 A=bed A! B!|ecad,ecadpst,ecadpt,ecadpt,ecadptm,bedptm,bedpsmt
A=abcd/e A! m@1 B?tpr n@6 B! A=bcde/_ B=qrs B=qrsp n@1 B! B=prst B! A!|abcde,ambcde,ambcden,ambcden,anmbcde,anmbcdeqrsp,anmbcdeprst,nmbcdprste
B?pqrst B! A=bd/_ B?tsqr m@- A=eba/_ B! A!|_,_,_,eba
A=cdb A! m@- n@8 n@0 A=cde A! m@- A=- B=pqts A! B!|cdb,cdb,cdbn,ncdb,ncde,ncde,n,npqts
A%cb A! B%rqtsp m@7 A%abde A! B! B%pqst A%be A! B!|cb,cbm,abmde,abmderqtsp,bemrqtsp,bempqst
B=trpq B! A%cd m@- m@3 m@4 A! n@7|trpq,trpq,trpmq,trpqm,trpqmcd,trpqmcdn
A%cba A! A%eab A! A%cedba B%prqst A! B!|cba,eab,cedba,cedbaprqst
B=_ B! A=cb B=sp B~ n@- A!|_,_,_,cb
B=r B! B=rp B! B=- A=deab A! A=bda A! A~ B!|r,rp,rpdeab,rpbda,rp,_
B=qst B! B=qrt B~ A=_/eda A!|qst,_,eda
A=c/e A! n@- n@5 m@8 A=_/dcbe m@- B=_/srp B?ps B! A!|ce,ce,cen,cenm,cen,cen,dcben
B=pqrst B! n@3 B=rtq B~ m@2 m@3 A=abcde n@4 A!|pqrst,pqrnst,n,nm,nm,mn,mnabcde
A=cb A! A=bacd m@2 A=ab A! A=- A?ebda A=bce B=r/tq A! A~ B!|cb,cbm,abm,bmce,m,mrtq
B=pq/rst B! B~ n@3 m@1 A=aec A!|pqrst,_,n,nm,nmaec
A=abcde A! m@3 A~ B=p/t B=_/sqtp B! B=pqrt/_ B!|abcde,abcmde,m,msqtp,mpqrt
A=cea A! A=be A! B=ptsr B=qrsp A=bcd A=- A=abde m@- A=de m@4 B! A!|cea,be,be,bem,bemqrsp,demqrsp
B=_/pst B! B=pr/q A=acde n@8 m@- B=t/sqrp m@1 A! B!|pst,pstn,pstn,pmstn,pmstnacde,msnacdetqrp
A=cad A! A=abcde B=ps B=trp B! A! A=eabd A!|cad,cadtrp,abcdtrpe,trpeabd
A%ead A! B=qrt A?abcde A! A%ae B! A!|ead,_,qrt,qrtae
B%sprtq B! A=_/_ A=b/cd B%trsp n@- m@7 m@4 B! A=abcd/_ m@- B~ A!|sprtq,sprtq,sprtqm,sprtmq,trspm,trsp,_,abcd
A?edbca A! B?srpt A~ B! n@7 B~|_,_,_,n,n
B%qrp B! m@2 B%qpt B~|qrp,qrmp,m
B=pqr B! B=prt r@3 B=qrp B=pqrst B!|pqr,pqr,pqrst
B=qrst B! B=pqrs B=pqrt n@- A%abcde A%ab B! A!|qrst,qrst,pqrt,pqrtab
B%ptrq B! B~ n@8 A=b m@- A!|ptrq,_,n,n,nb
B=sp/tr B! B=_/rs m@- B=_/ptq m@4 A%bce n@4 B! A?be A!|sptr,sptr,sptrm,sptrnm,ptnmq,ptnmq
B=rqps B! n@0 B~|rqps,nrqps,n
A=a/e A! m@- A~ m@- B=- B=qp/_ n@4 m@3 m@2 B!|ae,ae,_,_,n,nm,nm,nmqp
B=pqrst B! B=qs A=- A! B! A=ab A=abc m@8 A!|pqrst,pqrst,qs,qsm,qsmabc
A=cde A! A=eac A! B=qr/s A=bda m@4 A=bcde m@6 B=r/s n@4 B! A!|cde,eac,eacm,eacm,eacmn,eacmnrs,bcmnrsde
B%qtrs B! B?stqp n@4 A=ceb A! t@7 B!|qtrs,qtrsn,qtrsnceb,qrsncebt,nceb
B=- B! B=rst A=cde n@8 A! B!|_,n,ncde,ncderst
A%bcd A! m@0 A%bce A! n@- B%pts A%ceda A! B! A~ B%t B!|bcd,mbcd,mbce,mbce,mceda,mcedapts,mpts,mt
B%sq B! m@4 B%pqrst A=dbe A! B! B%pqrt B!|sq,sqm,sqmdbe,pqmdberst,pqmdbert
B=stprq B! A=bc B=_ B=pqt B! n@7 n@3 B=qrt m@7 A! B!|stprq,pqt,pqtn,pqtn,pqtnm,pqtnmbc,qrtnmbc
B=rs B! B=ptsq m@- A%adec A! m@3 B~ n@5|rs,rs,rsadec,rsamdec,amdec,amdecn
A?bedc A! A=acde A~ n@-|_,_,_
A%abcde A! n@5 B=pqrst m@5 A%a B! A!|abcde,abcden,abcdemn,abcdemnpqrst,amnpqrst
B=tpqr/_ B! A=_/abcde B=tpqsr/_ A! A=a/bcde B=p/qrt A?abd A! B!|tpqr,tpqrabcde,tpqr,pqrt
B=- B! m@- B=_/pqst B! B=- n@- B!|_,_,pqst,pqst,_
A%bc A! A%abcde A! A%ab A~ B%trqp B! B%qps p@8 B!|bc,abcde,_,trqp,trqp,qps
B%stpq B! B%pqrst A=cb/_ B! A=bc/_ n@3 A=_/bca B%pqrs B! A!|stpq,pqrst,pqrnst,pqrns,pqrnsbca
B%pst B! m@- B%prs A=c A=ab A! B~ A=abcde n@8 A!|pst,pst,pstab,ab,abn,abncde
A=dcab A! B=pqrst/_ n@3 A=abcd A~ B!|dcab,dcanb,n,npqrst
A%ad A! B%prst A%acde n@7 n@6 A! B! m@6 B%pqrs B!|ad,adn,adn,acnde,acndeprst,acndepmrst,acndepmqrs
A%ad A! A~ B=rst B! m@0 m@5 B=trpqs n@5 B!|ad,_,rst,mrst,rstm,rstmn,tmnrpqs
B=pqrt B! B=pqrs m@4 B! A=a B=qst B=pqrs m@8 A! B!|pqrt,pqrtm,pqrms,pqrsm,pqrsma,pqrsma
B%pqrt B! m@6 A=ae/_ A=cda/e m@1 B%trq n@1 A! B!|pqrt,pqrtm,pmqrt,pnmqrt,pnmqrtcdae,tnmrqcdae
B?tq B! m@- n@0 A%bc A! B?sqt A~ B!|_,_,n,nbc,n,n
A=_/ecad A! B=qrst/_ A=ade/_ B=_/t d@1 B! A! A=ac/de A!|ecad,edca,edcat,tade,tacde
A=ace A! n@3 n@4 A=bde B=pqrs A! B!|ace,acen,acen,bden,bdenpqrs
B=pqrs B! B~ A=bad A!|pqrs,_,bad
A=da/e A! m@5 m@2 A?abde A~ n@3 m@0 B=q/rst B!|dae,daem,dame,m,mn,mn,mnqrst
B?tr B! B=stprq n@- B! A=abcd n@0 A=aec B=spr B=qst A! B=prst A~ B!|_,_,stprq,nstprq,nstprqaec,nstprq,nprst
A=dbace A! B=- B! A=dac A! m@3 m@3 B=pqst m@8 B! A=edb d@0 A!|dbace,dbace,dac,dacm,dacm,dacm,dacmpqst,dacmpqst,edmpqstb
A=abcd/e A! m@2 B%tsr A=bd/e B! e> B%rst B! A!|abcde,abmcde,abmcdetsr,abmcdtsr,abmcdrst,bmdrst
B=_/pqst B! m@4 A=- B~ m@- n@4 n@4 n@7 n@2 A!|pqst,pqstm,m,_,n,n,n,n,n
A=a/bcd A! n@4 A=_/bce A=a/bcd n@- A!|abcd,abcdn,abcd,abcd
A%bc A! A%e n@1 B=qr A! B!|bc,bnc,en,enqr
B=qr/st B! B=pq/_ A=ade A! B! n@- m@1 m@8|qrst,qrstade,pqade,pqade,pmqade,pqadem
A=abde A! n@5 B=p/rs m@5 B! B=pqr/st r@5 B!|abde,abden,abdenm,abdenmprs,abdenrmps,abdenmpsqrt
B%pqt B! A=abcd A! m@6 m@7|pqt,pqtabcd,pqtabcmd,pqtabcdm
B%pst B! m@- A%ad B%pst B%q A! B!|pst,pst,pstad,qad
B=srt B! B=rst A=edc B=prs B! A! A=acd A=abce B=qst B! A!|srt,prs,prsedc,qsedct,qsabcte
B?qtsr B! B~ m@8 m@8 m@6 m@-|_,_,m,m,m,_
B=st B! B=spq A=cdab m@0 B=pr B~ A!|st,mst,m,mcdab
B%tpqs B! A%abcde A! m@7 B%pqtsr m@- B! B%tsr q@5 B!|tpqs,tpqsabcde,tpqsabcmde,tpqsabcde,pqtsabcder,ptsabqcder,trabscde
A%abce A! B=ptqs/_ B=_/st m@6 B=rptq/_ n@6 n@3 n@8 m@- B!|abce,abcem,abcemn,abcnem,abcemn,abcen,abcenrptq
B%pqst B! n@5 B%pst A=_/bc B! B%tsp A=ab/ce B~ A!|pqst,pqstn,pstn,n,nabce
A=eb A! B=pqr/s A=ec B! B=_/st s> A! B!|eb,ebpqrs,ebpqr,epqrc,ect
A=abce A! B%r B! B%qst B! B~ m@6 m@5 m@-|abce,abcer,abceqst,abce,abcem,abcem,abce
B=p/_ B! B=pqst/_ B! B=qpt/sr s@8 n@- B! m@3|p,pqst,pqts,pqts,qptsr,qptmsr
B=sqpr B! m@- B=tprq B! n@8 A=a/db m@- B=srtpq B=rqpt A?abd n@0 B! A!|sqpr,sqpr,tprq,tprqn,tprqn,ntprq,nrqpt,nrqpt
A=abcde/_ A! A=- A~ m@-|abcde,_,_
B?pqrt B! B~ n@6 A%acd A! n@- m@4|_,_,n,nacd,acd,acdm
B%pqrst B! B%qrst B~ m@6|pqrst,_,m
A=dac A! A=abcde m@1 A! A~ n@4|dac,dmac,mabcde,m,mn
B=trsp/_ B! B~ m@7 A=acde A!|trsp,_,m,macde
A=acd A! B=s/pt n@4 m@0 B!|acd,acdn,macdn,macdnspt
A=_/ac A! A?acde A! B=rtqps/_ B!|ac,_,rtqps
A=ced A! n@7 A=deab B=tsrpq A~ B!|ced,cedn,n,ntsrpq
B=p/_ B! B=pqr/s n@1 m@5 B?qsp B~|p,pn,pnm,nm
A%e A! n@2 A%abd A! A~|e,en,anbd,n
A%cd A! A%cde A%abcde A%bce A%baec A!|cd,baec
B=tspq B! B~ A=- A!|tspq,_,_
B=pqrs/t B! n@4 A%baed n@8 A%dace B=pqrs/t B! A!|pqrst,pqrsnt,pqrstn,pqrstn,pqrstndace
B=q/rt B! m@- m@2 B?srqt B!|qrt,qrt,qrmt,m
B=qrpt B! m@- m@7 n@0 B=pqr B!|qrpt,qrpt,qrptm,nqrptm,npmqr
B=pqrst B! m@2 m@5 B=qs B! B=trq n@6 B~ A=cda n@- A!|pqrst,pqmrst,pqrstm,qsm,qsmn,mn,m,mcda
A=bde A! B=rp B=pqrt A=ecad B! A~ B=pqt B! B=- B!|bde,bdepqrt,pqrt,pqt,_
B=qr/s B! n@6 m@7 A=cead A=abd A! A=eabd n@- A! A=dce A!|qrs,qrsn,qrsnm,qrsnmabd,qrsmabd,qrsmeabd,qrsmdce
A=abc/_ A! m@4 n@- A=bcde/_ A!|abc,abcm,abcm,bcmde
A%bed A! n@- B=qr A%cea A! B! A%dbeac B=- B! A!|bed,bed,cea,ceaqr,cea,dbeac
A=bde A! B=rqp B! A=cdeb n@4 A! n@1|bde,bderqp,bdernqp,cdernqpb,cnderqpb
A=e/bd A! B=pqrs/t A=_/abce m@5 A! A=dabc/e c@4 A=ec/ab B! A!|ebd,ebdm,abmce,abmec,abmecpqrst,abmpqrstec
B=p B! m@- B=st B=- A=bce A=abcde n@0 B! B=prt A! B!|p,p,np,n,nabcde,nabcdeprt
B=tr/_ B! m@2 B=psqtr/_ A%b B! A! A%abce n@2 B=pqrs/_ B! A!|tr,trm,psqtrm,psqtrmb,psnqtrmb,pnqrmbs,pnqrmasbce
B=pq/st B! m@- A?abcde A! B=pq/st B!|pqst,pqst,pqst,pqst
B?pqst B! B~ A%aedc A%ade n@- A!|_,_,_,ade
B=rs B! B=prt m@- B=qrst B~ m@6 A=abcde A!|rs,rs,_,m,mabcde
B=sqrpt B! B=pqrt A%c A! B! A?dc n@6 A!|sqrpt,sqrptc,pqrtc,pqrtcn,pqrtn
A=debc A! A=acde m@- B=pq/rst B=s/qrpt A! B!|debc,debc,acde,acdesqrpt
B?rstq B! B=qrs/_ A=cdb B! n@2 A! m@2 n@0 B=tqp/rs B!|_,qrs,qrns,qrnscdb,qrmnscdb,nqrmscdb,ntqmcdbprs
B=p/st B! B~|pst,_
B=- B! B~|_,_
B%qs B! A=_/dae A=ba/_ B%qrt A! A=ae/_ n@2 n@3 B! B%sq n@4 A! B!|qs,qsba,qsnba,qsbna,qrbnat,qrbant,qrante,sqane
B=pqrst B! B=tprq B! A=dc B=rt n@- B! A!|pqrst,tprq,tprq,rt,rtdc
B=qtps B! B~ n@3 A=adbce A!|qtps,_,n,nadbce
B%srqtp B! B%prst m@- n@7 n@1 B! B%rs B! B%pqrt B!|srqtp,srqtp,srqtpn,snrqtp,pnrst,rns,pnqrt
B%ps B! B~ A%bce m@2 A! m@4 m@8 m@3|ps,_,m,mbce,bcem,bcem,bcem
A=cdb A! m@2 A=b B=pqrst/_ B! B=r/st n@3 A! B!|cdb,cdmb,cdmbpqrst,cdmnbpqrst,mnbpqrst,mnbrst
B?prs B! B=pqrst A=e/ba A! n@4 B~ n@4 m@6 m@6|_,eba,eban,eban,eban,ebanm,ebanm
B=qtrp B! B=qrs B! n@- B=pqr A=abc/de A! B!|qtrp,qrs,qrs,qrsabcde,pqrabcde
A%abce A! B%t B%pst A%abcd B%prq B%pqst B! B~ n@4 A!|abce,abcepqst,abce,abcen,abcdn
B%ptsq B! B%stp A=ce/a A! m@- B!|ptsq,ptsqcea,ptsqcea,stpcea
B=sq B! n@8 A?bce A=ace A! B=qpt B!|sq,sqn,sqnace,qnacept
B=pqt B! n@3 B=pr B! m@6 A=da n@1 A=eb A?abde A! B=pqrt A~ B!|pqt,pqtn,pnr,pnrm,pnrm,pnrm,pnrm,pnqrmt
A=d/bac A! A=ab/e b@6 B%pqrs A~ B! B%rt B!|dbac,dacb,_,pqrs,rt
B=ps B! B=sprqt m@6 A=dbeac A! B! B=tsrp B! A=abe A! n@8 B=pqst B!|ps,psm,psmdbeac,smdbeacprqt,mdbeactsrp,matsrpbe,matsrpben,mapbenqst
A=_/cbaed A! A~ m@2 B=rsqt B?pqs m@- n@7 B=rs B!|cbaed,_,m,_,n,nrs
A=bcde A! A=cde A~ B=rpts m@3 B! n@4 m@7 m@-|bcde,_,m,mrpts,mrptns,rptnsm,rptns
B=t B! m@8 B~ A?ea A!|t,tm,m,m
B=_/pqrs B! m@8 A=d/ba n@2 B=_/rp n@1 A=a/c B! B?pqts A! B!|pqrs,pqrsm,pqnrsm,pnqrsm,nrmp,nrmpac,nmac
B=pqt B! B=srt A=bed A! B!|pqt,pqtbed,srtbed
B=st B! n@3 n@0 m@2 B=rqtp B!|st,stn,nst,nsmt,nmrqtp
A%bc A! n@- m@4 m@- A~ B=pst/_ B! B~|bc,bc,bcm,bc,_,pst,_
A=a/b A! A=- B%srtp B%qrst m@4 B%qt A! n@- B%pqrst B!|ab,abm,m,m,mpqrst
A%ac A! A%dbae c@5 m@- n@- B%qtpr A%cd B! B%tr A! A%bde A! B!|ac,ac,ac,ac,acqtpr,cdqtpr,bdqtpre,bdtre
B=_/pq B! B~|pq,_
A=_/bcad A! B=pr B?qt A=abce/_ A~ m@8 B=rpsq B!|bcad,_,m,mrpsq
B%pqt B! m@6 m@5 B?pst m@8 n@- n@- m@5 B! A=cade A!|pqt,pqtm,pqtm,pqtm,pqtm,pqtm,pqtm,m,mcade
B%pqst B! B%pqst A=bda/_ A! n@- B! B%qtrs B!|pqst,pqstbda,pqstbda,pqstbda,qtrsbda
B=_/pqst B! m@- m@3 A=bcd B=_/qsp n@- n@8 B! A!|pqst,pqst,pqsmt,pqsmt,pqsmtn,qsmnp,qsmnpbcd
A%aedcb A! A%cdbae A! n@3 B=psqt B!|aedcb,cdbae,cdbnae,cdbnaepsqt
B%tqs B! A?bd A! A=_/ae B%rs B! B%qt A=_/ecad B%tq n@- B! A!|tqs,tqs,rs,rs,tq,tqecad
A=- A! A~ m@- n@8 B%tsr m@3 B!|_,_,_,n,nm,nmtsr
B=- B! A=de n@0 A! B=pst A=abde B! A=- A! B=pqst B!|_,n,nde,ndepst,npst,npqst
B=sprt B! m@1 B=ptsqr m@6 t> A%ade n@4 A! B!|sprt,smprt,sprtm,sprm,sprmn,sprmnade,pmnadesqr
A=bc/d A! B=pqrst/_ m@0 B! A=acd/e A! A=abc/d B=rts/q B! A!|bcd,mbcd,mbcdpqrst,macpqrstde,macrtdesq,mabcrtsqd
A=abce A! A=- n@1 A! B=rpt A?bdac B! B~ A!|abce,anbce,n,nrpt,n,n
A%bce A! A%abc A%eca A%ace B%qrp m@8 A! B!|bce,bcem,acem,acemqrp
A%ace A! A%a A! A%abcde A!|ace,a,abcde
A%eab A! A%cda B=tq A! A%acde B=qsrt A! B!|eab,cda,acde,acdeqsrt
A=adc A! m@1 A~|adc,amdc,m
B=qt/_ B! n@- B~ A=cae m@7 n@7 A!|qt,qt,_,m,mn,mncae
A=acdb A! B=qt/spr A=ade B! A~ m@- m@3|acdb,acdbqtspr,qtspr,qtspr,qtsmpr
B%tpr B! B%rps n@- A=ea B%pqt B! B~ A=dbc n@0 A!|tpr,tpr,pqt,_,n,ndbc
B%qrs B! B%pqrst A?c A! n@1 B~ n@6 n@6|qrs,qrs,qnrs,n,n,n
B=p/qt B! n@3 B~ m@0 m@5 A=dcba A!|pqt,pqtn,n,mn,nm,nmdcba
B=pqrst B! A=- n@8 A! n@7|pqrst,pqrstn,pqrstn,pqrstn
B=ps B! B=pqrst B=pst A=a A! B~|ps,psa,a
A=eba A! B=tq A=abcde m@8 B=pqst B=srqt A~ B! n@2 n@2 B=qs B!|eba,ebam,m,msrqt,msnrqt,msnrqt,mnqs
A%bae A! B=sqtr A%abce A~ m@3 B! B=pst B!|bae,_,m,msqtr,mpst
A=bca A! n@- n@5 A?dab B=qrst B=pqrt B! A!|bca,bca,bcan,bcanpqrt,npqrt
B%sqt B! B%rsq B%pqt B~ A=abe A!|sqt,_,abe
B=pqt B! B=srqp A=ade B~ n@- m@0 A!|pqt,_,_,m,made
B=_/s B! A%ae m@5 n@7 B~ A!|s,sm,smn,mn,mnae
B=qst B! A=ac A! A=cea B=pt A! B!|qst,qstac,qstcea,ptcea
A=cb A! n@7 A=abce A! m@5 n@6|cb,cbn,abnce,abncem,abcemn
A=- A! B=rsqt n@1 m@0 B!|_,n,mn,mnrsqt
B%rtp B! m@7 A=abcde A!|rtp,rtpm,rtpmabcde
B=psr B! A=ebca m@8 A=ead n@8 B=rs B! A=- A!|psr,psrm,psrmn,rmns,rmns
B=qpr B! n@6 B=pqrt m@8 B~ A%acebd m@- A!|qpr,qprn,qprnm,nm,n,nacebd
A=adeb A! A~ B=tsqrp B!|adeb,_,tsqrp
B=psqr B! m@- B=- A%ceb A! B=pqrst r@4 B=ts B!|psqr,psqr,psqrceb,psqcreb,tsceb
A=- A! B=tsrp B=pqst n@4 A=bcde m@3 B=- A! B!|_,n,nm,nmbcde,nmbcde
B=- B! B=tq n@- B!|_,_,tq
A=ceab A! B=qt B! B=sqt B! B=qtsr A=bc A~ m@5 B!|ceab,ceabqt,ceabsqt,sqt,sqtm,qtmsr
B%rs B! A=- A=cdb/_ n@8 B~ A! n@- n@6 n@6 m@7|rs,rsn,n,ncdb,cdb,cdbn,cdbn,cdbnm
A%a A! B%s A%acd A! n@2 B!|a,acd,acnd,acnds
B=qtp/s B! n@5 n@6 m@0 A=- B=pqs/t B! A!|qtps,qtpsn,qtpsn,mqtpsn,mpnqst,mpnqst
B=tpq B! B=p A=_/ae A! m@5 B~ n@7 A=d/b A!|tpq,tpqae,tpqaem,aem,aemn,mndb
B=- B! A=- B?prst A=abce m@5 A! B! B=_/st B! A=acd B~ A!|_,m,mabce,mabce,mabcest,mabce,macd
B=rtsp B! B=- A=e/adc n@0 B~ A!|rtsp,nrtsp,n,neadc
A=de/_ A! A~ m@- n@6 m@- m@- B=_/sr B!|de,_,_,n,n,n,nsr
B=pr B! B=sp A=- B=pqt A! m@- B!|pr,pr,pr,pqt
A=abcde A! B=qrst A~ B! B=s B!|abcde,_,qrst,s
A=ebd A! A~ B%sqrp B%pqrst B! B?qrt B!|ebd,_,pqrst,_
B=prt B! A=abde n@2 B?tpsr m@0 m@7 A=abcde B! A!|prt,prnt,mprnt,prntm,nm,nmabcde
B=_/rtqsp B! n@8 B=s/rt m@8 m@6 B! m@8|rtqsp,rtqspn,rtqspnm,rtqspnm,rtnms,rtnsm
B%pqs B! B~ n@8 A=be A!|pqs,_,n,nbe
B=tq B! B=sq m@8 A%bcd A%cdae A! m@7 B!|tq,tqm,tqmcdae,tqcdaem,sqcdaem
B=pqs B! A%cdae B~ n@2 m@5 A!|pqs,_,n,nm,nmcdae
A%abcd A! m@3 A%acd n@- m@0 B=q/t n@8 m@6 B?rst b> B=pqrst/_ B! A!|abcd,abcmd,abcmd,mabcd,mabcdn,abcdnm,acdnm,acdnmpqrst,adnmpqrst
A=edbca A! m@- B=pqrt/_ n@6 B!|edbca,edbca,edbcan,edbcanpqrt
A%ceba A! n@2 m@8|ceba,cenba,cenbam
B=qrs/t B! B~ A%be A! n@4|qrst,_,be,ben
B=pr B! B=trp B! B=pqst A%bea B! B=sq n@- B! A! B~|pr,trp,pqst,pqst,sq,sqbea,bea
B=rst B! m@2 n@- A%_ n@4 B=q A! B!|rst,rsmt,rsmt,rsmtn,rsmtn,mnq
B%tqp B! n@6 A=acd B~ A!|tqp,tqpn,n,nacd
A=_/d A! B?qrt A=_/ab n@- B! B=trp/_ A! B!|d,d,d,ab,abtrp
A=cdeab A! B%pt B! A=dab A! n@1 A=da B%qr B! A!|cdeab,cdeabpt,dabpt,dnabpt,dnabqr,dnaqr
B=pq/rt B! B=pr/tqs B! B=p/s B=rt/ps B!|pqrt,ptrqs,rpst
A?acde A! A=ace n@6 A~ B%qt B! B~|_,n,n,nqt,n
B=p/s B! A=adebc B=prq/_ B! A! B=pr/st p@7 B!|ps,prq,prqadebc,rqadebcp,radebcpst
B=- B! A=ae B~ A=bcd A! n@- m@5|_,_,bcd,bcd,bcdm
A%abcde A! m@6 B=q/rs A%cde m@8 B! A!|abcde,abcdem,abcdem,abcdemqrs,cdemqrs
B=rq B! n@- A=acbd n@2 B=qr A=abe n@- n@6 A! B!|rq,rq,rqn,rq,rqn,rqnabe,qnaber
A%beac A! m@7 n@- n@4 m@4 A%abcde B%pq B! B%spr A! B!|beac,beacm,beacm,beacnm,beacmn,beacmnpq,abcdmnpqe,abcdmnsper
A%acdb A! B?qst A~ B! B~|acdb,_,_,_
B=_/sqr B! A=cbae n@- B?qsp m@8 A! B!|sqr,sqr,sqrm,sqrmcbae,mcbae
A?bcd A! m@- A=- A! n@8 B%srqp n@1 B!|_,_,_,n,n,nsrqp
A=abcde A! B=pqt m@- A~ B! B~ n@1|abcde,abcde,_,pqt,_,n
B?pqst B! B%rps A=ebc A! B!|_,ebc,ebcrps
A=adbc A! n@1 A=bdac m@- m@4 A! A=eacbd A!|adbc,andbc,andbc,andbmc,nbmdac,nmeacbd
A%cabe A! A?abde B=tp/r A%eb n@0 B=r/t B=_/tspr A! B!|cabe,ncabe,neb,nebtspr
B=srq B! B~ A=- A=_/_ m@- A!|srq,_,_,_
A=bce A! n@7 n@3 B=sqrp A~ B=stq m@0 B! m@1|bce,bcen,bcen,n,mn,mnstq,nmstq
A=abde A! B=_/qrst B! n@6 A=abde a@6 B=q/rst A! B!|abde,abdeqrst,abdeqrnst,bdeqrnast,bdeqrnast,bdernastq
B=qrt B! B=- A=a/cde B=ts A! A=bd/e B! A!|qrt,qrtacde,tacdes,tesbd
B=- B! B~ m@5 n@2 m@8 m@8|_,_,m,mn,nm,nm
B=pst B! B=qst B=pqr A%ed A%bcd B~ A!|pst,_,bcd
B=r/t B! B=prs/t B=srpq/_ B! m@- B=qs/t A=acde A! B!|rt,srpq,srpq,srpqacde,qacdest
A%eabd A! A~ n@2 B=pqs/_ B!|eabd,_,n,npqs
B=qprt B! B?rt B~ m@0 m@2 A=cab A!|qprt,_,m,m,mcab
B=qrst B! B=psqt B! A%ecd A! n@2|qrst,psqt,psqtecd,psnqtecd
A=dcb A! m@7 n@3 m@5 A=abcd A~|dcb,dcbm,dcbnm,dcbnm,nm
B=stpr B! A=- B=- m@7 B~ A=abd A! A=ce A!|stpr,stprm,m,mabd,mce
A=becd A! B=_/prqs B! A=cad n@- A!|becd,becdprqs,becdprqs,cadprqs
A=bd A! m@0 m@0 n@1 n@- B%r B!|bd,mbd,mbd,mnbd,mbd,mbdr
A=bea A! m@- B%rts A~ B!|bea,bea,_,rts
A=- A! A?eca B=_/q A! A=abd A! m@3 B! A=ebdc n@7 A!|_,_,abd,abdm,abdmq,abdmqn,ebdmqnc
A=bc/d A! A=dec/_ m@- B?pqrst B! n@7 A! m@1|bcd,bcd,bcd,bcdn,decn,dmecn
B%pqrs B! n@- A=baed B~ A! A?abcd A=acde A!|pqrs,pqrs,_,baed,acde
B=qsrt B! B?pqrst A=abed B! B=pst A=abcde n@8 m@5 B! A! m@0|qsrt,_,n,nm,nmpst,nmpstabcde,mnpstabcde
B=qtsp B! B=qrt A=eadb A=bce B=st A=abcde B~ A!|qtsp,_,abcde
B=pqt B! B=qrst B! B=pqst n@2 n@0 A=baec B=rsqtp A=bae A! B!|pqt,qrst,qrnst,nqrst,nqrstbae,nrsqtbaep
B%rsp B! B%pqt A=- B! B%prt n@- B! B%pqrst A! B!|rsp,pqt,pqt,prt,prt,pqrst
B%sr B! m@4 m@- A=cbed B%rtspq A! A=bc B! A!|sr,srm,sr,srcbed,rtcbedspq,rtbspqc
B%pqrs B! A?cbe m@1 A! B%pqrt s@6 B%qrst B~|pqrs,pmqrs,pmqrs,pmqrs,m
B=qr B! B?qrst m@- B~ n@7 A=b/ce A!|qr,qr,_,n,nbce
B=rstqp B! B=pqst B! m@- A=abe A!|rstqp,pqst,pqst,pqstabe
B%trq B! B%rts A=abc A=e B~ A!|trq,_,e
A=acd/e A! A=bcd/e n@- A! n@7|acde,acde,bcde,bcden
A%bde A! A%dbe A! A~ m@- B=pqt B!|bde,dbe,_,_,pqt
B%rtps B! B~ A=- n@- A! n@-|rtps,_,_,_,_
B=tpsrq B! n@- n@- B=pqrst p> n@2 B!|tpsrq,tpsrq,tpsrq,tsrq,tsnrq,nqrst
A%bc A! n@4 A~ m@5 B=qspr/_ B!|bc,bcn,n,nm,nmqspr
B%pqrs B! A=ace A! B%pqrt B!|pqrs,pqrsace,pqrtace
A=ae A! A=dcae m@4 A~ n@4 n@- n@0|ae,aem,m,mn,m,nm
B%pst B! m@3 B%prts B%st B! A=_/c B%stpq B! A=c/a B%_ A! B!|pst,pstm,stm,stmpq,stmpqca,mca
A=acd A! n@8 m@- A=adbe m@1 A=abe A! m@3 m@2 m@2|acd,acdn,acdn,amcdn,amnbe,anbme,anmbe,anmbe
A=ad/_ A! A=_/abde a@7 B=rtspq B! A~ m@-|ad,da,dartspq,rtspq,rtspq
A=ad A! A=ed A=eb B=spr A! A=ebcda m@0 B! A!|ad,eb,meb,mebspr,mebsprcda
B=pqrst B! A%de B=qrst B! A! A%dec A~ B~|pqrst,qrst,qrstde,qrst,_
B%trq B! B%pr A=abcde B! m@5 m@8 A!|trq,pr,prm,prm,prmabcde
A=ace A! n@- B=_/pqrt A=aed m@5 B=_/st m@7 n@8 A! B!|ace,ace,acem,acem,acemn,aemnd,aemndst
A=ecbd A! A=ebcda A! m@4 B%pqrs A~ B!|ecbd,ebcda,ebcdma,m,mpqrs
A=be A! n@- B%stpqr B%sq B! B~|be,be,besq,be
B%pqr B! B%trqp n@8 B! n@- B~ A%eabc n@7 n@3 n@8 A!|pqr,pqrn,trqnp,trqp,_,n,n,n,neabc
A?bcd A! B=rts B! A~ m@- B=qpr B!|_,rts,rts,rts,qpr
B=tpsr B! A%cbda m@- A! B~|tpsr,tpsr,tpsrcbda,cbda
B=qs B! n@- B=prst B! B=pqt A=a/be B=pqst B! B=qstr B=pqrst B! A!|qs,qs,prst,pqst,pqrst,pqrstabe
B=rtp B! B~ A=abde A! A=ac A! n@- A=be A!|rtp,_,abde,ac,ac,be
B=_/qrst B! B~ A%bc A! A~|qrst,_,bc,_
B=pqrst B! A%abc A! B=rps B=pqrt B=rst A%acde A! n@3 m@- B!|pqrst,pqrstabc,pqrstacde,pqrnstacde,pqrnstacde,rnstacde
A=bc/d A! B=qst B! B?sqt B!|bcd,bcdqst,bcd
A%ace A! B=qrst A%ab A~ B!|ace,_,qrst
A?cdeab A! n@5 A=deb B=qsptr/_ A! B!|_,n,ndeb,ndebqsptr
A=ce A! A=cde B?prs B! A! A=dbae A!|ce,ce,cde,dbae
A=be A! B=sqpt A~ B! B=sptq m@1 n@- B!|be,_,sqpt,smqpt,smqpt,smptq
B=pqrs B! B=srtp q> m@1 A=_/abc B=qrst B! n@2 A!|pqrs,prs,pmrs,mrst,mrnst,mrnstabc
B=tsrpq B! B=tsqpr B~ A%ebca A!|tsrpq,_,ebca
B=pstr/_ B! B=_/pt A%abd B! A! A?bcde B=_/tpq A! B!|pstr,pt,ptabd,pt,tpq
B%rs B! A=- A! A=ceb B%rtp B~ A~|rs,rs,_,_
B=pqs B! B=psrqt A=abcd B=- A! B!|pqs,pqsabcd,abcd
A=acd A! B=pqrt B! B=trsp A~ B!|acd,acdpqrt,pqrt,trsp
A=_/dec A! n@8 B=tr A=cda/e B! A!|dec,decn,decntr,entrcda
B=trqp B! m@- B=pqr A=b A=ade A! B!|trqp,trqp,trqpade,padeqr
A%bdce A! A~ m@1 m@1 m@8 m@2|bdce,_,m,m,m,m
B%rsq B! A=abc B~ A=be A!|rsq,_,be
B?pstrq B! B=pqrt B=pqrs B~ A=becd/_ m@8 A! A=bdca/e A!|_,_,m,mbecd,mbdcae
A?bc A! B=q/s B! B=qrt/_ A?ec B~ A!|_,qs,_,_
A%bde A! A%adecb B=prstq B! A%bacd B=tqrp A%ade A! B!|bde,bdeprstq,adeprstq,adetqrp
B=qtr B! A=ecbad A! n@3 m@0 B=rt n@3 m@8 m@8 B!|qtr,qtrecbad,qtrnecbad,mqtrnecbad,mqtnrecbad,qtnrecbamd,qtnrecbamd,nrecbamdt
B=rq B! B~ A=ac/ed m@8 A!|rq,_,m,maced
A%abcde A! B?tqr m@8 A%bce B%rsq B! B~ A!|abcde,abcdem,abcdemrsq,abcdem,bcem
B=pqrt B! B=sq A=ebd A! n@3 p@4 B!|pqrt,pqrtebd,pqrntebd,qrntpebd,sqnebd
A=- A! m@6 A=abe n@3 A=acde A! A=acde A!|_,m,mn,mnacde,mnacde
B=pqrst B! B~ n@0 n@3 n@-|pqrst,_,n,n,_
B=qst B! B~ A=- A! A=d/bae A=- n@8 A!|qst,_,_,n,n
A=abde A! B=_/sp A=c B! A!|abde,abdesp,spc
B=stqr B! B=rpqt n@- A=abde m@5 A! m@7 B!|stqr,stqr,stqrm,stqrmabde,stqrabdme,rabdmepqt
A=cde/_ A! m@2 m@- A=ab/e B=_/pst A! B!|cde,cdme,cde,abe,abepst
A?db A! m@5 B=trqs m@- B=qst B! n@1 n@4|_,m,_,qst,qnst,qstn
A%cde A! A%bcd B%rp B%tsqp m@0 m@8 n@- A! B!|cde,mcde,cdem,cdem,bcdm,bcdmtsqp
A=ab A! B=rt/pq B! n@4 A=acd n@- A! B~|ab,abrtpq,abrtnpq,abrtpq,artpqcd,acd
A?eabc A! m@4 A=abcde n@5 n@5 A!|_,m,mn,mn,mnabcde
B=tr B! A=cd A=acedb m@- B=rst A! B!|tr,tr,tracedb,racedbst
A=ade/_ A! B%stq n@8 A=a/de A! m@7 B! B%prst B!|ade,aden,ande,andem,andemstq,andemprst
B%qrst B! B%pqst B~ n@7|qrst,_,n
B=tqsrp B! A%acde B?pqt B=qrst B=qrtp t> A?bca A%b m@8 A! B!|tqsrp,qsrp,qsrpm,qsrpmb,qrtpmb
A=abc A! n@4 A=abce A=- A!|abc,abcn,n
B=qsrt B! A%deb B=pt B! B=trps A%eda A%bc A! A%abc A%cd A! B!|qsrt,pt,ptbc,ptcd,tcdrps
A=abc/de A! B=pqrst n@4 n@3 B! B=- B! n@4|abcde,abcdne,abcnde,abcndepqrst,abcnde,abcdne
B=- B! B=pqrt m@1 B=qsrp A%bcde A%bc A%bcde B! A!|_,m,mqsrp,mqsrpbcde
B=ptrq B! A=be/_ B=rt m@3 B! A! A=ad/be n@4 A!|ptrq,ptrmq,rmt,rmtbe,rmtbne,rmtnadbe
A=dacbe A! B?str A=abe a> A! B!|dacbe,dcbe,be,be
B=s B! m@4 B=tspq m@3 A%edca A! B!|s,sm,sm,smedca,tsmedcapq
B%trqp B! n@1 A=_/e B%rtp q@6 A! A=_/dbae B! A!|trqp,tnrqp,tnrpq,tnrpqe,rntpe,rntpdbae
B=trq B! B=pqst B! m@7 B=sqtp A%ce n@- B=tp n@0 B! A!|trq,pqst,pqstm,pqstm,npqstm,ntmp,ntmpce
B?prt B! A=abc B?tsp n@5 B=qsr A=abcde B! A!|_,n,nqsr,nqsrabcde
A=bce A! B=_/qst B=qrt/s n@5 B!|bce,bcen,bcenqrts
B?pqt B! A%edba B%qstpr B! B%trs B! A! A%acd m@6 B%ps B! A!|_,qstpr,trs,trsedba,trsedbma,psedbma,psacdm
A%c A! B%pstq A%bcde B! A?ab n@- A! B~ A%ceba A!|c,cpstq,cpstq,pstq,_,ceba
A?ce A! n@5 m@- n@4 m@4 A~ n@7 B=pq/t B!|_,n,n,n,nm,nm,mn,mnpqt
A?abcd A! A=cde A! n@7 m@6 B=- m@8 B! n@3|_,cde,cden,cdenm,cdenm,cdenm,cdenm
A=dbea A! B=pqr/st m@3 B! B=pq/st A=bde A! m@1 s@4 A~ m@7 B=qs/_ B!|dbea,dbema,dbemapqrst,bdempqrst,bmdepqrst,bmdespqrt,mspqrt,spqrtm,qms
A=abcd A! n@4 A~ m@2 B%rqt B! B~ n@0 m@2|abcd,abcdn,n,nm,nmrqt,nm,nm,nm
B=_/ps B! m@5 A=de/_ A! m@-|ps,psm,psmde,psde
B=- B! A%edb A! m@- A%abd A~ B~|_,edb,edb,_,_
A=abcd A! B=srt/p m@- A~ B!|abcd,abcd,_,srtp
A=_/adc A! A=edbc/_ A! A=ab/_ B=pr/sqt B! A!|adc,edbc,edbcprsqt,abprsqt
A=cadb A! A=- A! A=cde B=qrsp m@8 B! A! A?abde B=- A! B!|cadb,_,m,mqrsp,mqrspcde,mqrsp,m
A=acde A! A=abcde A! A=acde A! B%sqr A~ m@5 n@4 B!|acde,abcde,acde,_,m,mn,mnsqr
A%abcd A! A%ebdc n@8 m@7 B=pqr/s A%bcde A! B!|abcd,abcdn,abcdnm,bcdenm,bcdenmpqrs
A=deb A! m@6 A~ B=rpq m@1 n@8 m@0 B!|deb,debm,m,m,mn,mn,mnrpq
A?dac A! B=rqp/s B! n@- A?adeb A! B=_/prst B! n@5 B=sp/t B!|_,rqps,rqps,rqps,prst,prstn,tnsp
A=bcde A! A=acd m@1 A! m@8 B=pqs B!|bcde,bmcde,macd,acdm,acdmpqs
A%acd A! n@- A%abcd A! A%eca A! m@- m@5|acd,acd,abcd,eca,eca,ecam
A?cd A! B%rtqps B! B%rps A~ n@5 B%prst B!|_,rtqps,rtqps,rtqpsn,prstn
B=prs B! m@- m@8 n@6 A=ac/b B=prst B~ A!|prs,prs,prsm,prsmn,mn,mnacb
A=da A! A=- m@8 A=cda B=ptqsr/_ m@1 A! A=eda B=_/trpqs A~ m@1 B!|da,dam,dma,cdma,m,m,mtrpqs
A=bcd A! B=rqt A=bcd n@5 m@5 A=ce A! B!|bcd,bcdn,bcdnm,cnme,cnmerqt
B=q B! n@1 n@6 A=bce B=- B~ m@0 A!|q,qn,qn,n,mn,mnbce
B%pqst B! m@4 B%pqr n@0 B! B%pqst A=abce A! B!|pqst,pqstm,npqstm,npqrm,npqrmabce,npqsmabcet
B%pt B! B%pqst B%pqrst B%q B! A=- A!|pt,q,q
B=qrs/t B! B=rst/_ n@2 n@2 s> B! B=rs/t m@- B!|qrst,qrnst,qrnst,qrnt,rnt,rnt,rnt
A=a/bce A! A=- n@5 A~ n@8 B=psqrt B! n@0 n@0|abce,abcen,n,n,npsqrt,npsqrt,npsqrt
A=abcde A! B=rtpsq B! m@- m@8 n@5 m@2 B=prst B!|abcde,abcdertpsq,abcdertpsq,abcdertpmsq,abcdenrtpmsq,abmcdenrtpsq,abmcdenprst
B=pr/t B! B=p/rt B! n@1 B=- m@8 A=bdcae/_ B! A!|prt,prt,pnrt,pnrtm,nm,nmbdcae
A=be A! m@- B=s B! A~ m@1|be,be,bes,s,sm
B=srt/_ B! B=qr/s B! n@7 B=pr/t B! n@5 A%acb A!|srt,qrs,qrsn,prnt,prtn,prtnacb
B%qrp B! A=abde A! m@- B%qrst m@1 B!|qrp,qrpabde,qrpabde,qmrpabde,qmrsabdet
B=- B! B=pqrs B! A=edbc B~ m@8 n@7 A!|_,pqrs,_,m,mn,mnedbc
A=bde A! A=de A=abcd A! B=tprq B! B=qrt B!|bde,abcd,abcdtprq,abcdqrt
B=pqrs B! m@- n@0 n@8 B=qs A=eabcd A?dcab A! B!|pqrs,pqrs,npqrs,pqrsn,pqrsn,qsn
B=pqst B! B=sqrtp B! n@- m@- B~ n@7 m@3|pqst,sqrtp,sqrtp,sqrtp,_,n,nm
A%ae A! B=prsqt m@6 n@- A~ B!|ae,aem,aem,m,mprsqt
A=cead A! B%pts n@8 B! n@- A~ B%qr n@- B!|cead,ceadn,ceadnpts,ceadpts,pts,pts,qr
B%qrt B! B%qrt B~ A%edc n@5 m@5 A!|qrt,_,n,nm,nmedc
A%ec A! A%abce B%pqrt A! A%ade m@3 B! A%eacdb A!|ec,abce,abcme,abcmepqrt,eacmdpqrtb
A=abe A! B=prst B! m@- B=- B=pst B?pqr A~ B!|abe,abeprst,abeprst,prst,_
B?prst B! A=abcd m@- n@- B=ptqs A! B! A=ae B=prst B~ A!|_,_,_,abcd,abcdptqs,abcd,ae
B%pq B! B%pqt B! A=bce A! B%pqrts B!|pq,pqt,pqtbce,pqrbcets
B%p B! m@0 B%pqst B! A=cdbe B%tsqp A! B! B%pqst n@1 B!|p,mp,mpqst,mpqstcdbe,mtsqpcdbe,mntsqpcdbe,mnpqstcdbe
B%pqrs B! B%prst B! A%cdab B%pt m@1 B%pstq n@- B%r B! A!|pqrs,prst,pmrst,pmrst,rm,rmcdab
B=qrs B! B~ A=ceab/d A=a/_ A!|qrs,_,a
B%psq B! m@5 B%srq B! A=bcd/e A! A~ m@5 B~ n@4|psq,psqm,srqm,srqmbcde,srqm,srqm,m,mn
A?ade A! A=ae m@7 B=- A! B!|_,m,mae,mae
A%abce A! A%abde A%bcde n@- A! m@6 B=stpq B!|abce,abce,bcde,bcdem,bcdemstpq
B=qprt B! B=qrst B! B=pqrt A=abce A! r> A=abcd A! A=acd n@7 A! B!|qprt,qrst,qrstabce,qstabce,qstabcd,qstabcdn,qstacdn,pqtacdn
A=abcde A! B=ps n@1 B! m@8|abcde,anbcde,anbcdeps,anbcdepsm
A=be A! A?cebda A! B=- A=abde B! A=abc A~ B=t/pq B!|be,_,_,_,tpq
B=_/pqrst B! B=pqrst/_ B=r/tp A=acd n@4 A=abde B=- n@- n@- q@1 A! B!|pqrst,pqrsnt,pqrst,pqrst,pqrst,pqrstabde,abde
A=dc/e A! n@0 n@- A=_/dac n@6 A=b/c A!|dce,ndce,dce,dcen,nbc
B%pst B! m@1 n@3 n@1 m@5 B%prst n@- m@0 B~ A=ace A!|pst,pmst,pmsnt,pnmst,pnstm,pstm,mpst,m,mace
A%bd A! n@1 B=prst/_ m@- B! m@2 A%bc m@5 A! A?abde A!|bd,bnd,bnd,bndprst,bnmdprst,bndprmst,bncprmst,nprmst
B=prtq B! B=tqsrp B~ n@1 A%bcde A!|prtq,_,n,nbcde
B=qtrs B! m@6 n@- B~ A%cdb A! m@3 A%ace A! A%eba A!|qtrs,qtrsm,qtrsm,m,mcdb,cdbm,acem,ebam
A=cdb A! B?tpr A=bd n@7 n@6 n@7 B=pqrt n@5 A! A=ac B! A!|cdb,cdbn,cdbn,cdbn,cdbn,bnd,bndpqrt,npqrtac
A=_/ba A! n@4 A=_/acde B=qrst m@- A! B!|ba,ban,ban,ancde,ancdeqrst
B=pqr/st B! B=_/strq B=_/prst A%bcde B=- B! A!|pqrst,_,bcde
A=- A! B=pqt B! B=pqrst A=ce/_ B=p A! B!|_,pqt,pqtce,pce
B=pqrs B! m@3 n@8 A=abde n@5 n@- B=sqrpt m@3 B! A!|pqrs,pqrms,pqrmsn,pqrmsn,pqrms,pqrms,msqrpt,msqrptabde
B=pqrs B! m@- n@0 B=tqsr B! A=adb A!|pqrs,pqrs,npqrs,ntqsr,ntqsradb
B=pqrs/t B! A%abde B=_/prs B! A!|pqrst,prs,prsabde
A=bcde A! B=stqrp A=acde m@0 B! A!|bcde,mbcde,mbcdestqrp,macdestqrp
B=q B! A=cdeab m@- n@3 B=pqst B! B=qprts B=pr A! B=qstpr B~|q,q,qn,pqnst,pqnstcdeab,ncdeab
B=sr/tp B! B=ps/t A%ab n@5 A%abd B=- B! B?pqrst B=t/pq n@0 B! n@4 A!|srtp,srtpn,n,n,ntpq,tpqn,tpqnabd
A%edc A! B=- n@- A%abc B! A! B=st/_ B!|edc,edc,edc,abc,abcst
A=ed/a A! m@2 A=c/dbea A! B=pqrst B!|eda,edma,mdbeac,mdbeacpqrst
B=qsrt B! m@4 B=t n@4 m@- B~|qsrt,qsrtm,qsrtnm,qsrtn,n
B%pqr B! B~ A=ecadb A! m@8 A=abce n@1 A!|pqr,_,ecadb,ecadbm,encadbm,nabmce
A%ebdac A! B=qpsr/t n@3 A?acde A! B! B=- B!|ebdac,ebdnac,n,nqpsrt,n
A=cda A! A=- A=bc A=ebda m@- B=qrs/t A=e A=cde A! B!|cda,cda,cde,cdeqrst
A=a/e A! n@3 B%pqrs B! A=_/eb m@3 a@3 A! A=e/ab A!|ae,aen,aenpqrs,aenmpqrs,enmapqrs,enmpqrsb,nmpqrsabe
A=abd A! B=t B=prst A=ace B! n@8 A=eab m@2 n@0 m@6 A!|abd,abdprst,abdprstn,abmdprstn,nabmdprst,nabdprmst,neabprmst
A=ecba A! A?adec n@- A=ced b@6 n@6 n@7 A=abe A!|ecba,ecba,ecab,ecabn,ecabn,anbe
B=sqtr B! A=abcde n@3 m@6 A! A~ B~|sqtr,sqtnr,sqtnrm,sqtnrmabcde,sqtnrm,nm
A%abcde A! B=- m@- A%bde A! B!|abcde,abcde,bde,bde
A=abc A! m@6 B=sqt A?cbae B! A!|abc,abcm,abcmsqt,msqt
A=acde A! n@8 A=- A! B%tqs A=bcde A! A=eb B! A! A=ecba A!|acde,acden,n,nbcde,nbcdetqs,netqsb,netqscba
B=qst/_ B! A=- B~ A!|qst,_,_
B=tsr/p B! B=_/qrst A=ab A! n@4 B=_/pqrt A=dba A! n@0 B=pqr/st B!|tsrp,tsrpab,tsrpnab,tsrpndba,ntsrpdba,npqrdbast
A%cea A! A%eb m@- B%qst B! B~ A%b A! m@8|cea,cea,ceaqst,cea,b,bm
B=rq/st B! B=- q@5 B! A=- B=pqrs/_ n@0 A=a/cde A! B!|rqst,rstq,_,n,nacde,nacdepqrs
B=pqt B! B~ n@- A=bcaed A! A=b A!|pqt,_,_,bcaed,b
B=- B! n@5 m@0 n@7 B=qrt m@5 A%dca m@2 n@6 B! A!|_,n,mn,mn,nm,nm,mn,mnqrt,mnqrtdca
A%cde A! A%cab m@- A! n@- B=_/p A?abcde A! B! A%abde A!|cde,cde,cab,cab,_,p,pabde
B=_/trs B! A=ab B~ n@5 n@8 m@3 m@8 A!|trs,_,n,n,nm,nm,nmab
A%deac A! A?abd A%abce A! B?st B%pqst n@- A%ced A%bcd A! B!|deac,abce,abce,bcd,bcdpqst
B%tqrps B! m@- A%dabce B%qrtsp n@5 A! r> B!|tqrps,tqrps,tqrpsn,tqrpsndabce,tqpsndabce,qrspndabce
A%bcde A! n@2 B=pqrs B! B=qpr A~ B?st B!|bcde,bcnde,bcndepqrs,npqrs,n
B=tqr/_ B! A=b/e B?tr B! B?qst n@2 n@3 B! A!|tqr,_,n,n,n,nbe
A%bec A! n@3 A~ B%pst B!|bec,becn,n,npst
A=bce A! m@4 m@1 n@6 A=ca e@4 n@1 A=bde n@5 B=pqrs A~ B!|bce,bcem,bmce,bmcen,bmcne,bnmce,bmcen,mn,mnpqrs
A%bce A! A%edc A! n@- A%eadbc n@8 B?s A! B!|bce,edc,edc,edcn,eadnbc,eadnbc
A=abe A! A=cdba m@1 B=q/rs A! m@5 A?cabe B! A!|abe,ambe,mcdba,cdbam,cdbamqrs,mqrs
B=qrs B! n@- m@0 A=a/ce n@4 B=pqs B~ A=ad/_ A!|qrs,qrs,mqrs,mqrsn,mn,mnad
B=- B! B=qs/t n@1 A=abc B! m@5 B?pqrt n@8 A! B!|_,n,nqst,nqstm,qstmn,qstmnabc,mnabc
A=deb A! B=pqst A=abce A! A=- B! A! B~ A~|deb,abce,abcepqst,pqst,_,_
A=abce A! m@- m@1 B=sqr B! n@3 B=stp B! B=rqts B!|abce,abce,ambce,ambcesqr,ambncesqr,ambncestp,ambncerqts
B%qst B! m@7 B?srqpt B~ m@7 m@2|qst,qstm,m,m,m
B=rp/s B! m@6 B=_/rqpst A=aeb A! B!|rps,rpsm,rpsmaeb,rqpsmaebt
A%a A! A?abcde A! A%cade A!|a,_,cade
A=ab/cde A! n@3 A=ad/_ A! B=prt A=abce/_ A=cab/_ B=strq A~ n@3 B!|abcde,abcnde,and,n,n,nstrq
B=_/pqs B! A%abd A%abce m@8 m@- m@6 A%ce A!|pqs,pqsm,pqs,pqsm,pqsmce
B%pqst B! A=_/abcde m@- A! A~ B%qrst B~|pqst,pqst,pqstabcde,pqst,_
A?debc A! B?qst m@5 A=abcd m@0 B! B=qrst B~ n@- A=ea A!|_,m,m,m,m,m,mea
B%pqrt B! B~ A=_/cd m@6 n@8 A=b/_ A! A=a/bde A!|pqrt,_,m,mn,mnb,mnabde
A%abc A! B=qtrs B! n@5 A%bcde B=pqr A%dae B! A!|abc,abcqtrs,abcqtnrs,abcpqnr,daepqnr
B=qr B! A%bce B=pqr r@7 B! A! m@6|qr,qr,pqr,pqrbce,pqrbcem
A=cad A! A?dbae B=qr/s n@- A=dce m@1 A=acb B=sp/r B=pqr/s A! B!|cad,cad,cmad,macb,macbpqrs
B=ptsr B! A=abc/e A=abe/dc B=qt m@- m@0 B! B=prt A=abc/de B! A!|ptsr,ptsr,mptsr,mqt,mprt,mprtabcde
B=pt B! m@3 m@3 m@- A=abd n@7 A!|pt,ptm,ptm,pt,ptn,ptnabd
B=qstr B! m@- B=tsp A=deb B~ A=bc A!|qstr,qstr,_,bc
B=sptq B! n@- B~ n@4 A=abcd n@2 A! A=_ A~|sptq,sptq,_,n,n,nabcd,n
B=sq B! A%acde A! B=rtq A?aedc B! A!|sq,sqacde,rtqacde,rtq
A=_/acde A! B=_/pqrs B! A=_/cbe A~ m@2|acde,acdepqrs,pqrs,pqmrs
A=_/ba A! n@7 B=qprt A=ace/_ B! B~ n@- n@2 a@2 a@8 A!|ba,ban,banqprt,ban,ba,ban,bna,bna,nace
B=ps B! m@- A%abcd n@2 n@5 A!|ps,ps,psn,psn,psnabcd
A=bcde A! B%pqrst n@0 A=beadc B! A!|bcde,nbcde,nbcdepqrst,nbepqrstadc
A=c A! m@2 A=dc B=spr B=qpt B! m@0 A=be n@7 m@0 A!|c,cm,cmqpt,mcqpt,mcqptn,mcqptn,mqptnbe
B=rpqs B! B=pst B=tspr B=pt m@0 n@- A=ba s@1 A! B!|rpqs,mrpqs,mrpqs,msrpq,msrpqba,mpbat
B?pqt B! n@4 B=pq m@3 B!|_,n,nm,nmpq
A=b/cd A! A=acd/_ A~ n@- B%rsqt m@3 B! m@0|bcd,_,_,m,mrsqt,mrsqt
B=q/r B! B=- n@4 A%edb A%bcde A! B! m@5 B=qspt/_ A%cda m@3 B! A!|qr,qrn,qrnbcde,nbcde,nbcdem,nbcmde,nbcmdeqspt,ncdmaqspt
B=_/rp B! A=dca m@- B=qr/s n@7 B! A!|rp,rp,rpn,nqrs,nqrsdca
B%pqt B! B%ptq n@4 B! m@- m@4 A=ab A!|pqt,pqtn,ptqn,ptqn,ptqnm,ptqnmab
B=qt/r B! n@- B=tsqpr/_ B=prs/t n@7 B! B?sp B=_/rq A=- s@2 A! A?bcdea A! B!|qtr,qtr,qtrn,nprst,npsrt,npsrt,npsrt,nrq
A=- A! m@6 B=sqrp B=qrst A=_/be B=rt m@5 B! A!|_,m,m,mrt,mrtbe
A=aecd A! m@0 A=abcde B=qrt B=rpq m@4 A! B!|aecd,maecd,aecdm,abcdme,abcdmerpq
B=pst B! A=_/dcbe A! A~ n@3 m@2 m@-|pst,pstdcbe,pst,pstn,psmtn,pstn
A=acd A! A~ m@8 m@4 m@7 B=spr B! n@1|acd,_,m,m,m,mspr,mnspr
B=tpqs B! A=ed/bca n@- n@7 A! A=- A! B=- n@3 m@6 B!|tpqs,tpqs,tpqsn,tpqsnedbca,tpqsn,tpqns,tpqnsm,nm
A%c A! n@- B=_/pr n@6 B=trs/p B=r/qp n@1 B! B=p/rt B!|c,c,cn,cn,cnrqp,cnprt
B%pt B! B~ A=abce A! A=ad A!|pt,_,abce,ad
A%ebd A! n@4 A~ B%qsrt B! B%qrst m@8 B~|ebd,ebdn,n,nqsrt,nqsrtm,nm
A%abcde A! B?prst B! B%t B?qst B! A%abe A!|abcde,abcde,abcde,abe
A%bda A! B%tqpr B! B~ A%acde m@- A!|bda,bdatqpr,bda,bda,acde
B%st B! A=ab B%qrs m@- B~ A=adbe A! A=cde A!|st,st,_,adbe,cde
B%qrs B! A=_/bae A! m@1 B%sqt q> B!|qrs,qrsbae,qmrsbae,mrsbae,mqtbae
A=bc/de A! A=_/adbe A! A~ B=pqrst B=pqrt B!|bcde,adbe,_,pqrt
B=pqrs B! m@1 A=bc A?adb B=st A=dcae A=acbe m@1 A=abc B! A!|pqrs,pmqrs,pmqrs,mst,mstabc
A=bce A! A=dae n@2 n@5 B=t B=- B! A=abcd B~ A=dba A!|bce,bcne,bcen,bcen,bcen,dbna
A?ab A! m@7 m@- B=ptrsq A~ B=rqp m@6 B!|_,m,_,_,m,mrqp
B=pt/r B! A=bad/_ n@1 A! B=- B!|ptr,pntr,pntrbad,nbad
A=abc A! B?spq A=abde n@4 B?qsr B! B=_/rt m@1 B=_/pqr m@- m@3 A! B!|abc,abcn,abcn,ambcn,abcn,abcmn,abmnde,abmndepqr
A%bcde A! A%dceab A! A%abde A!|bcde,dceab,abde
B%qrst B! A=be B%pqrst B%qtp A! B! A~ n@-|qrst,qrstbe,qtpbe,qtp,qtp
A%aec A! B=rqp B! B=rspq m@1 B!|aec,aecrqp,amecrqp,amecrspq
B?pqst B! A=ab/c B=qr/_ B=tsq/r m@- m@3 A! B!|_,_,m,mabc,mabctsqr
B=qpt B! B=pqrst B! B=pqs B=ptsr A=ae/_ B! A!|qpt,pqrst,ptsr,ptsrae
A?bce A! n@- B=spqr/_ A%a n@0 B! B=p/tsr B=qr/_ m@4 B! n@- A!|_,_,n,nspqr,nspqmr,nqmr,qmr,qmra
A=acde A! A=bde B=prst B=sptr n@- A! B!|acde,acde,bde,bdesptr
B%tsp B! m@6 B~ m@- m@- A?abcd A! A=b A!|tsp,tspm,m,_,_,_,b
A=abc/de A! m@4 n@6 n@- B=prs A=cdae/_ B=t A! B!|abcde,abcdme,abcdmen,abcdme,cmdae,cmdaet
A=abc/de A! B=pqrst m@4 m@6 B! A=c/adb A=ec/_ A! B=stq B!|abcde,abcdme,abcdem,abcdempqrst,ecmpqrst,ecmstq
A=aeb A! n@1 B=q/rs B! B=p/qs B~ A~|aeb,aneb,anebqrs,aneb,n
B=pqrt B! n@1 A%aecd B=ps B! n@4 B~ A!|pqrt,pnqrt,pns,psn,n,naecd
A%cd A! n@8 A%baec A! B=qps n@- B!|cd,cdn,banec,baec,baecqps
B%sqt B! B%rst A=bce m@- B~ A!|sqt,sqt,_,bce
A%abe A! A?abcde n@7 A!|abe,aben,n
A=cd/_ A! A=_/be A! B=q/rts A~ B!|cd,be,_,qrts
A=abc/e A! m@- B=t/ps A=abce/_ A=eda/c m@7 B! A!|abce,abce,abcem,abcemtps,edamtpsc
B=rpqt B! A=ad B=p B! A! B=stq A=ead A! B!|rpqt,p,pad,pead,eadstq
B=tpsr B! A%bac m@7 B=qpsr n@4 m@5 A! B! A%bcde b@8 A!|tpsr,tpsrm,tpsrnm,tpsrnm,tpsrnmbac,qpsrnmbac,qpsrnmacb,qpsrnmcdbe
B=pqrt/_ B! B=qt/_ B~ m@1 m@6 A=acd A! n@6 A~|pqrt,_,m,m,macd,macdn,mn
B=_/qrs B! m@- n@4 B=pqrst/_ B!|qrs,qrs,qrsn,npqrst
B=qs B! m@6 B=qrpt A%abd B! n@2 m@7 B=spr B! B~ n@6 A!|qs,qsm,qmrpt,qmnrpt,qnrptm,nspmr,nm,mn,mnabd
A=ab A! B%qs B! m@- A~|ab,abqs,abqs,qs
A=ae A! A=abce A~ B%spqr m@- B!|ae,_,_,spqr
A?acd A! m@8 n@3 n@- m@3 n@6 A=abc/de A=abc/d m@4 A!|_,m,mn,m,m,mn,nm,nmabcd
B=ptq/r B! m@2 B=qrst/_ B~ A%abd n@- A!|ptqr,ptmqr,m,m,mabd
B=qrt/_ B! m@- B=p/qst A=bcde B! A! B?qs B!|qrt,qrt,pqst,pqstbcde,bcde
A%bcd A! B=pqr/t A%ce A?ade B! A%beda d> A! A%abcde A!|bcd,bcdpqrt,bcpqrt,bepqrta,abpqrtde
A=ed A! B=qst m@- A=aed n@1 B! A!|ed,ed,end,endqst,aendqst
A=b A! A=edc A! B=pqrs B=qpts n@6 B!|b,edc,edcn,edcnqpts
A=ace/_ A! m@4 m@0 m@-|ace,acem,mace,ace
B=- B! m@4 B=_/pqrt n@3 n@1 A=bc/ad B=_/rsq B! A!|_,m,mn,mn,mnrsq,mnrsqbcad
A%cad A! B=r A~ B=tsqrp B! m@- B=tspq B~|cad,_,tsqrp,tsqrp,_
A=abcde A! A=- B%sp A! A?abcde A! A=abcde A! B!|abcde,_,_,abcde,abcdesp
B=pqs B! B=qrst n@- B!|pqs,pqs,qrst
A%bca A! A%eda A~ n@1 B%pst B!|bca,_,n,npst
A=a/bc A! A=c/ad n@1 B%srptq B%s A=d/e A! A=ead/b B! A!|abc,anbc,nde,ndes,neadsb
B=psq B! A?abcd A=c/ebd A! A=ac/de e@4 d@0 A=_/e A! m@5|psq,psqcebd,psqcebd,dpsqceb,psqe,psqem
B=qrst/_ B! m@6 B=_/pqrst B=_/pqrs A=d/_ n@6 A=a/e A! B!|qrst,qrstm,qrstmn,qrstmnae,mnaepqrs
B=_/ptq B! B=pqr/t B=p/q B! n@5|ptq,qp,qpn
B=- B! m@6 A%bda B=qst/_ A%abec B! B=pqrs/t B=_/prt B! B=_/sq A! B!|_,m,mqst,mprt,mprtabec,mabecsq
A%cadbe A! A%adc n@2 m@2 A!|cadbe,candbe,camndbe,admnc
B=qr B! B=rtpq B! B=pqst A=abcde A! B! B?qrst A=ecd e> B! A!|qr,rtpq,rtpqabcde,pqabcdest,pqabcdst,abcd,cd
A%bd A! A%bde n@6 A! n@3 B=- B! A%bcde A! n@- A%ace n@3 A!|bd,bdn,bdne,bden,bden,bcdne,bcde,bcdne,acen
A%ace A! B%rtqs n@5 A%abcde A! A%abcd B! A%abde B%pqrst B~ A!|ace,acen,abcnde,abcndertqs,abcnde,abdne
B=qst B! n@- A=ceda A=bacd m@- n@1 B=qrs B?stp B?pqst A! B~ A=abce A!|qst,qst,qst,qnst,qnstbacd,nbacd,nabce
B=qrst B! B=sprq A=ad/ec m@0 B! A! A?bcde A! B=qrs B! A=_/dc A!|qrst,mqrst,msprq,msprqadec,msprq,mqrs,mqrsdc
B=pqrs/_ B! B?qspr A%abcde n@7 B=pst/_ A! B!|pqrs,pqrsn,pqrsnabcde,psnabcdet
A?abde A! n@2 m@5 B%pqst B! B%srpt m@- A%edca n@3 B! n@7 A!|_,n,nm,nmpqst,npqst,pqsnt,srpnt,srptn,srptnedca
A?d A! A%bce B=pqrt m@- m@2 m@- n@0 B! A!|_,_,m,_,n,npqrt,npqrtbce
B=rs B! A=ace B=prst A=edb r@8 A! m@5 B! n@2 B=rqpt B!|rs,sr,sredb,sredbm,spredbmt,spnredbmt,nredbmqpt
A=a/bde A! A=a/bce B=trp n@1 b@8 m@- B! n@8 B=pqrs A~ B!|abde,anbde,andeb,andeb,andebtrp,adebtrpn,trpn,pnqrs
B=qrst B! m@2 B=- A=dc B! A!|qrst,qrmst,m,mdc
B?rp B! B%sr m@3 B! n@2 A=ace m@7 B%qrt A=be A! A=becda B! A!|_,m,msr,msnr,snrm,snrmbe,qnrmbet,qnrmbetcda
A=adb/e A! B=_/qst B! B=psq/rt n@1 B! A=d/a A!|adbe,adbeqst,andbeqst,andbertpsq,ndrtpsqa
B=pts/q B! B=qr/ps A?dacb B! B=tp/s A! B!|ptsq,qrps,qrps,stp
B=pqrst B! A=cdba m@1 m@1 n@1 A!|pqrst,pmqrst,pmqrst,pnmqrst,pnmqrstcdba
B%sprqt B! B%rp B%qprs q> m@3 n@3 B%qrst B!|sprqt,sprt,sprmt,sprnmt,qrsnm
A%bca A! B=qr/t n@- B=sr/_ n@2 m@1 B! B=pq/_ B?trspq A~ B!|bca,bca,bcna,bmcna,bmcnasr,mnsr,mn
A=abcde A! B=spqr B! A=aecb B=qs B! A!|abcde,abcdespqr,abcdeqs,aeqscb
A=cbe/_ A! B=rtsq A~ B!|cbe,_,rtsq
A%abde A! m@6 B=q/t A%becd n@2 n@8 A! A%dabc A%cbda B! A!|abde,abdem,abndem,abdemn,becdmn,becdmnqt,cbdamnqt
B=qr B! A?bad A!|qr,qr
B%tsprq B! A%ecab n@7 B%rt A%abcde B~ A!|tsprq,tsprqn,n,nabcde
B=stqr B! n@8 n@- B?pr n@7 r@2 A=ecabd A! n@4 B! n@6|stqr,stqrn,stqr,stqrn,strqn,strqnecabd,strqnecabd,necabd,ecabdn
B%pqrst B! B%pqrs A=edb/_ A! B! m@6|pqrst,pqrstedb,pqrsedb,pqrsedmb
A%bcde A! B=pqs A%abde B=r B! B=pstr m@- A%deba B~ A%abcde A!|bcde,bcder,bcder,bcde,abcde
B%prst B! n@8 B%psq B%qsprt B!|prst,prstn,qsprnt
A%acde A! A%abc m@4 m@3 B%qrpts m@- B! A!|acde,acdem,acdme,acde,acdeqrpts,abcqrpts
B%st B! m@0 A%cde A! n@4 B%pqrst B!|st,mst,mstcde,mstcnde,mpqcnderst
A=ceb A! m@- A=acde n@1 A! B=spr A=- A! B!|ceb,ceb,cneb,acnde,n,nspr
B=sqpr/_ B! B=rsqt/_ s@1 s@1 A%bcd B! m@- A! B=_/qrt B!|sqpr,qspr,qspr,rsqt,rsqt,rsqtbcd,bcdqrt
A%ade A! B%rqs A%cab n@1 A! m@6 m@2 B%q n@4 n@- B!|ade,ande,cnab,cnabm,cnmab,cmabn,cmab,cmabq
A=dbace A! B=p/qrst A=ace B! B=rpq/_ A~ B!|dbace,dbacepqrst,pqrst,rpq
B?tps B! B=tr/sp B! B=r/_ A=b/ac A=a/_ B~ A!|_,trsp,_,a
A=dcb/a A! A~ m@0 B%tsp B! B~|dcba,_,m,mtsp,m
A=abe/_ A! B=srp/_ B! A=_/decb A!|abe,abesrp,srpdecb
A=ceabd A! B=_/pqt n@2 A~ B=_/sqtp n@8 B!|ceabd,cenabd,n,n,nsqtp
A=dba A! B=qrs B! n@3|dba,dbaqrs,dbanqrs
B=pqrs B! B=p B~ A%cdbe m@7 A! A%ab A!|pqrs,_,m,mcdbe,mab
B%pqr B! n@6 n@7 B%prs n@4 A=abcde n@6 m@4 B! A!|pqr,pqrn,pqrn,pqrn,pqrn,pqrnm,prsnm,prsnmabcde
A=dcba A! B=qr/t m@6 m@2 A~ B=qrt/_ B!|dcba,dcbam,dcmba,m,mqrt
A=ebacd A! A~ B=qrt B=qpr m@8 B! n@8 B~|ebacd,_,m,mqpr,mqprn,mn
B=pq/rs B! A%bde B=_/pqst A! A%dcb A~ B=- B! n@-|pqrs,pqrsbde,pqrs,_,_
B=- B! n@4 A=edb/c A=b/eda A!|_,n,nbeda
B=_/ps B! n@5 B~ A=ab/c A=a/_ A! n@1 n@1|ps,psn,n,na,an,an
B%prtq B! A=ea B%qpt A! n@4 B! B%spt B!|prtq,prtqea,prtqnea,qptnea,sptnea
B=- B! B~ A=ecbad A! m@6|_,_,ecbad,ecbadm
B=qp B! m@0 B=qst A=abc B! A!|qp,mqp,mqst,mqstabc
A%abce A! A?abe A! A?cbea B=- m@7 B! B=qrs/t B! A!|abce,_,m,m,mqrst,mqrst
B%tpqs B! B%qst m@3 B! B%qt B! A=abde B%prs m@8 B! A!|tpqs,tpqms,qstm,qtm,qtm,prms,prmsabde
B=tpsq B! A%ade B?qstpr n@2 B=rqsp m@7 B! m@8 n@2 A!|tpsq,tpnsq,tpnsqm,nrqmsp,nrqspm,rqnspm,rqnspmade
A%abe A! A~ B%pqrst n@- n@- n@- B%trspq B!|abe,_,_,_,_,trspq
B=_/qt B! B=_/qt m@4 n@1 B!|qt,qtm,qntm,qntm
A=abde A! m@6 A~ B%sqr B! m@8 B%qpt B!|abde,abdem,m,msqr,sqrm,qptm
B%q B! A=bde n@- B%qst n@4 n@- n@3 B! A!|q,q,qn,q,qn,qnst,qnstbde
A=bcde A! n@4 B=st n@0 A=- B! A!|bcde,bcden,nbcde,nbcdest,nst
B=qtr B! m@0 B=qrs B! m@6|qtr,mqtr,mqrs,qrsm
A=bcde A! A=dba B?rt m@6 A~ B%rp B!|bcde,bcdem,m,mrp
B%pt B! B%qrst A%bcde m@3 A! B! B%rqst s@2 B!|pt,ptm,ptmbcde,qrmbcdest,qrsmbcdet,rqsmbcdet
B%pqst B! m@4 m@2 n@3 A=cadeb B%pqrs A! B!|pqst,pqstm,pqmst,pqmnst,pqmnstcadeb,pqmnrscadeb
A=aeb A! n@1 A=deacb B=qrs n@7 B! A!|aeb,aneb,aebn,aebnqrs,deacbnqrs
A=ac/d A! m@8 A=_/abde A~ n@5 m@5 m@- B=qr B=qst B!|acd,acdm,m,mn,nm,n,nqst
B=tsr B! m@7 B=qstp n@- B!|tsr,tsrm,tsrm,qsmtp
B%pqst B! B~ n@2 n@4|pqst,_,n,n
B%ptr B! B%prst A%eca n@8 B! n@4 B~ A!|ptr,ptrn,prsnt,prstn,n,neca
B=s/_ B! n@- B=trs/qp B! n@- B=rs/t B! n@3 n@3|s,s,trsqp,trsqp,rst,rstn,rstn
B%pqrt B! B%qrpt B!|pqrt,qrpt
A=abcd A! A=bcd m@3 A=ea B=- B! A! A=cde A!|abcd,abcmd,abcmd,eam,cdem
B?rst B! m@5 A=ade n@2 B%pqrt A! B~ A~|_,m,mn,mnade,mnade,mn
A%bcde A! A~ B=pt B! m@4 n@-|bcde,_,pt,ptm,ptm
B=pqrst B! B=qs B~ A=abe A! A~|pqrst,_,abe,_
B=prt B! A=bc A=cd A! A=abce B=pqst B! n@7 n@- m@5 A!|prt,prtcd,pqstcd,pqstcdn,pqstcd,pqstcmd,pqstabcme
A=_/bd A! A=abd/e A=d/e A! B=pr A~ B=pqst m@8 B!|bd,de,_,m,mpqst
A=- A! A=edb B%pqrs A! A~ m@4 n@7 B!|_,edb,_,m,mn,mnpqrs
A=ab A! m@6 A=bde n@- a@4 A=decb A!|ab,abm,abm,bma,decbm
B=q/rst B! B~ m@- n@6 A%abcd A!|qrst,_,_,n,nabcd
A%abe A! A%ecdba n@- A%ade A%cdabe A%bcea A!|abe,abe,bcea
B%qt B! A%aebdc n@- n@5 n@2 A! A%dbcae A!|qt,qt,qtn,qtn,qtnaebdc,qtndbcae
B=- B! A?edb B=qrtp A! n@5 n@6 B!|_,_,n,n,nqrtp
B=trq B! B=rs B! B=srq B! B~ m@5 m@-|trq,rs,srq,_,m,_
B%r B! n@- n@6 A=abcde/_ A=- B%pqrst A=_/c m@3 B%pqrt n@- m@- n@1 A! B!|r,r,rn,rnm,rm,r,rn,rnc,pncqrt
A=acde/_ A! B=rp A=abc/d A=d/ac n@8 n@1 B! A!|acde,acden,ancde,ancderp,ndrpac
B=sprq B! n@5 n@3 A%adcbe n@4 A!|sprq,sprqn,sprnq,sprqn,sprqnadcbe
B=_/pqrst B! B=_/pq m@2 s@8 B!|pqrst,pqmrst,pqmrts,pqm
A%decb A! B%pqst B%sqpr B! A%abce m@7 B%qrt B! B%pq n@2 B! A!|decb,decbsqpr,decbsqpmr,decbqrtm,dencbqrtm,dencbpqm,abncepqm
A=abde A! A?b A~ B=pr/qt n@7 B!|abde,_,n,nprqt
B=pr B! m@5 B=pqst B! A=d/e A! A=e/b A!|pr,prm,pmqst,pmqstde,pmqsteb
A=abcd A! B=- B! B=_/srq B!|abcd,abcd,abcdsrq
A%caebd A! A%abcd A! A%debc B=tpr B! d@3 B=stq B=rst A! B!|caebd,abcd,abcdtpr,abcdtpr,debctpr,debcrst
A=ab/cde A! B=prt B! m@4 n@8|abcde,abcdeprt,abcdmeprt,abcdmeprnt
B%pqrst B! A=ad/cb A! A~ B%trpsq B!|pqrst,pqrstadcb,pqrst,trpsq
B=r/t B! n@1 B=srt/_ B=qts/_ A=bce m@7 m@5 m@3 B=_/prqs A! B!|rt,rnt,rntm,rntm,rntm,rntmbce,nmbceprqs
A=bdce A! A=abcde d> A! B=p m@7 B!|bdce,bce,abcde,abcdem,abcdemp
A%abcd A! B=_/pqt m@5 A~ m@0 m@- B=_/rst m@5 B!|abcd,abcdm,m,m,_,m,mrst
B=pqs B! A=acd A! B=qs B! A=dbcae A! m@5 A=acd A!|pqs,pqsacd,qsacd,qsdbcae,qsdbcmae,qsmacd
A=edb A! m@3 A=abcd A~ B%tprs m@7 m@0 B!|edb,edbm,m,m,m,mtprs
B%pst B! n@2 A=b A! A=abce n@6 A! A~|pst,psnt,psntb,pstbn,pstabnce,pstn
B=pqr B! m@6 A?abce A! A=d/abc B=tspq B! B?pqrst B! A=_/cd A!|pqr,pqrm,pqrm,tspqm,m,mcd
A=abcde A! A=cd m@4 n@5 A~ B=pqrs m@5 B!|abcde,abcdme,abcdmne,mn,nm,nmpqrs
B%pqst B! B%srt A=ade/_ A! A=- m@1 n@4 A! B!|pqst,pqstade,pmqstade,pmqsntade,pmqsnt,smrtn
A=acde A! B=sqp B! n@4 B=pqs m@2 n@4 B!|acde,acdesqp,acdensqp,acmdensqp,acmdnesqp,acmdnepqs
B=- B! B~ A?abd A!|_,_,_
B%rqs B! A=cadb A=ace n@- A=be A!|rqs,rqs,rqsbe
B%tp B! n@3 A%acde B%t A%ecdba B%trsq t@4 B! A!|tp,tpn,pnt,rntsq,rntsqecdba
A=acde A! B=pqs B! n@5 A=- d@7 A! n@3 B=pst A?ad B! B=qpt A! B!|acde,acdepqs,acdepnqs,acepnqsd,pnqs,pqsn,psnt,psnt,qpnt
A=cde A! m@- n@- B=- B! B~ m@8 A~|cde,cde,cde,cde,cde,cdem,m
B=strq B! n@2 B=pq B=prs A=ae A=bcde B! n@7 n@1 A!|strq,stnrq,nprs,prsn,pnrs,pnrsbcde
A?bc A! B=rtq A=dcba A! B!|_,dcba,dcbartq
B%qrst B! B%rqtp A=bedc n@4 B?spr n@8 B?qr B%rpts B! A!|qrst,qrstn,qrstn,rptsn,rptsnbedc
B=rs B! A=c/bad n@1 A! m@1 n@1 n@1 B~ m@-|rs,rns,rnscbad,rmnscbad,rnmscbad,rnmscbad,nmcbad,ncbad
A%cdbe A! A%ad n@- e@0 B=tr A! m@7 B!|cdbe,cdbe,ecdb,ad,adm,admtr
A=abde A! A~ B%q n@- B!|abde,_,_,q
B%pqrst B! B~|pqrst,_
B=pq B! B=pqrst A=_/aebcd A=_/ce m@8 A=cde/_ A! m@4 A=ed/_ A! B!|pq,pqm,pqmcde,pqcdme,pqmed,pqmedrst
B=pqrst B! B=- n@7 A=abcd B! m@- A!|pqrst,pqrstn,n,n,nabcd
B=- B! n@6 B=pst A%daecb A%dce m@5 B=p B! B=t A! B!|_,n,nm,nmp,nmpdce,nmdcet
B=s/qr B! n@8 m@1 n@- B~ A?cdaeb A!|sqr,sqrn,smqrn,smqr,m,m
A%abc A! n@4 A~ B=pqs/_ B!|abc,abcn,n,npqs
A=b/ecd A! A?ecb A! A=_/ced A! m@4 A=a/bce A! m@5|becd,_,ced,cedm,bcema,bceam
B%rst B! B%psqtr n@7 m@0 n@2 A%eadc B! A!|rst,rstn,mrstn,mrnst,mpnsqtr,mpnsqtreadc
B=tqspr B! A=a/bcd m@3 A=d/_ n@4 n@- A!|tqspr,tqsmpr,tqsmnpr,tqsmpr,tqsmprd
B=st/qr B! A=be n@- B?rqst n@2 B=p/q B! n@- A?ab A!|stqr,stqr,stnqr,nqp,qp,qp
A=acd A! B=pq/rs A~ m@- m@7 n@4 B=pqr/st B=p/qst B!|acd,_,_,m,mn,mnpqst
A?dcba A! n@8 B=qrp/_ m@2 m@4 B=qrs/p B! A~|_,n,nm,nm,nmqrsp,nmqrsp
B%pqts B! B%pq B%ps A%ebca B! B%pqs m@6 n@5 A! B!|pqts,ps,psm,psmn,psmnebca,pqmnebcas
A=- A! B=spqrt B! n@2|_,spqrt,spnqrt
A=dbae A! n@- B=tqps B! A=cd B=pqrt n@6 n@6 B! A! A=cd A!|dbae,dbae,dbaetqps,dbaetqnps,dbaetqnps,dbaenpqrt,cdnpqrt,cdnpqrt
A%ecba A! A~ n@5 n@- n@8 B%pqrst B!|ecba,_,n,_,n,npqrst
B=pqs B! B=pqt A=dca n@3 A! B! B=ps A=ade B! A!|pqs,pqsn,pqsndca,pqndcat,pndcas,pnasde
B%trpq B! n@5 B%tqs A=ecab A=abde B~ A!|trpq,trpqn,n,nabde
A%ecadb A! A%c B=q/rt n@1 A! B!|ecadb,encadb,cn,cnqrt
B=qrsp/t B! m@- B=pqrst/_ A=b r> B! B=qt/_ A! B!|qrspt,qrspt,qspt,pqrst,pqrstb,qtb
A%a A! A~ m@2|a,_,m
B=- B! B=tqps m@- n@2 A%dbea A! B!|_,_,n,ndbea,ndbeatqps
B=tpsr B! B=psr B~ m@3 n@-|tpsr,_,m,m
A=dab A! A=cde B=tpr n@6 B! m@8 m@6 n@1 A!|dab,dabn,dabntpr,dabntprm,dabntpmr,dnabtpmr,cdntpmre
A=cde A! m@6 m@1 n@- A=ace m@- A! m@-|cde,cdem,cmde,cmde,cde,ace,ace
B=- B! m@- n@- m@8 m@4 m@0 A=dca B=pqrst A=abcde B! B=sp B! A!|_,_,_,m,m,m,mpqrst,msp,mspabcde
B=prst B! n@0 B=trps A=bcd A=dbce B~ A! n@8 A?a A!|prst,nprst,n,ndbce,dbcen,n
B?pst B! n@4 n@2 A%abcde B=p/qrt A! m@- B!|_,n,n,nabcde,nabcde,nabcdepqrt
A=abcd A! m@1 n@3 A=bc m@8 A! n@8 n@8|abcd,ambcd,ambncd,abncdm,bncm,bcmn,bcmn
B?pt B! B=pqrst B~ A%ced A%cdb A%debc A%abce A!|_,_,abce
A%cda A! B=st/rq B=_/p A%ed B=- A?bcd B=p/rs B! A!|cda,cdaprs,prs
A=a/cd A! m@- B?rst B! B~ n@5|acd,acd,acd,acd,acdn
A%dc A! A~|dc,_
A%cda A! A?dceab A~ B%qtsr B!|cda,_,qtsr
A%dbeca A! n@0 B%pst m@2 A%dabec e@8 B! A~|dbeca,ndbeca,ndmbeca,ndmbcae,ndmbcaepst,nmpst
B=pqrs B! B=qst m@8 A=deb B! B=rt A=deac m@4 B=pr A! B!|pqrs,pqrsm,qsmt,qstm,qstmdeac,mdeacpr
A=baed A! A=dca m@0 A! m@1 A=ade n@6 A!|baed,mbaed,mdca,dmca,dmcan,mande
B%qr B! n@- B~|qr,qr,_
B=pqrs B! m@2 m@0 B=t B! A=abcde A=dabe A!|pqrs,pqmrs,mpqrs,mt,mtdabe
A=abd A! A=cdb n@2 n@6 B%prsqt m@- n@- A! A=ecd A! B!|abd,abnd,abdn,abdn,abd,cdb,ecd,ecdprsqt
A=ce A! n@5 B=tpqs/_ B! A?dc A! A=ad A! B=p/qs B!|ce,cen,centpqs,ntpqs,ntpqsad,npadqs
B=pr/s B! n@2 B~ n@7 A%acde A! m@1 m@2 A%abc A~|prs,prns,n,n,nacde,nmacde,namcde,nm
B=_/s B! m@6 A=ac/e n@- A=_/adce B=pr/_ n@- B=p/qt m@7 A! B!|s,sm,sm,sm,sm,smadce,madcepqt
A%bc A! A%dabec A%ceab c@5 A! m@6 B=pqst B!|bc,bc,ceab,ceabm,ceabmpqst
B=prst B! B=pqs n@8 A=abc/d A! B! m@8 A=b/cde B=pst B=rst B! A!|prst,prstn,prstnabcd,pqsnabcd,pqsnabcdm,rsnabcdmt,rsnbcdmte
B=- B! n@- B=trq B! A=dc/_ B=qrst A! m@2 n@- B!|_,_,trq,trqdc,trmqdc,trmqdc,mqdcrst
A%ace A! B=r/tq A%abe c> B! B=_/rs A! A%bace n@2 A! n@5 B!|ace,ae,aertq,aertq,aenrtq,bcnrtqe,bcrtqne,bcners
A=abde A! B=rst B! m@1 A=bcad n@- A! B?ps A=- A! B!|abde,abderst,ambderst,ambderst,mbcadrst,mrst,m
B=rqstp B! A%deca B=pst A%abcd B! B=prs n@- A%abc B=q A! B!|rqstp,pst,pst,pstabc,abcq
A%ebad A! m@- B%tsrp B! B%q B!|ebad,ebad,ebadtsrp,ebadq
A%bde A! A~ n@1 m@0 n@1|bde,_,n,mn,mn
B=prt B! m@4 B=p A=eac A=abcde B! B=pst A! B!|prt,prtm,pm,pmabcde,pmabcdest
A=bcde A! B=sq A=- m@- A! A=- A! B!|bcde,bcde,_,_,sq
B=_/rp B! B=_/pqst A%bec A! A%cd m@8 B! B=tpr/_ A! B!|rp,rpbec,rpbecm,pbecmqst,pcdmqst,cdmtpr
A=bcde A! m@- n@0 B?srt B! B~|bcde,bcde,nbcde,nbcde,nbcde
A=dcbae A! B=tps/_ A=abce n@0 d@7 B! A! n@3 A~ m@8 B=_/rpqst B!|dcbae,ndcbae,ncbaed,ncbaedtps,nabcetps,abcnetps,ntps,ntpsm,nmrpqst
B=qrt B! B=sqt A=dbaec A! A?bde A! B!|qrt,qrtdbaec,qrt,sqt
B=qtrs B! A=abd m@- m@- A!|qtrs,qtrs,qtrs,qtrsabd
B=rst B! n@2 A=ade B=pqst B=- B! B=tpsq B! A!|rst,rsnt,n,ntpsq,ntpsqade
B=rst B! A=ade A=dabe B~ A! A=- A!|rst,_,dabe,_
A%ead A! A?abcde m@0 A! m@1 m@2 B=prt m@6 B!|ead,mead,m,m,m,m,mprt
B=pqrs B! n@8 m@- A=cdeb m@- B=pqst A=abce n@- m@5 A=abce n@4 B! A!|pqrs,pqrsn,pqrsn,pqrsn,pqrs,pqrsm,pqrsnm,pqsnmt,pqsnmtabce
B%qps B! B%pqrst B! m@7 A?be m@- B%tsp A! B!|qps,pqrst,pqrstm,pqrst,pqrst,tsp
A?acd A! m@- A~ m@- B=qrt B=qrst B!|_,_,_,_,qrst
A=adceb A! B%sq A=aedb m@- n@3 n@- A! A=ade A! B!|adceb,adceb,adcneb,adceb,aedb,ade,adesq
A=abd A! B=qst A=bd A! A?abde m@5 B! n@- A=cde m@4 B=pqt n@3 A! B!|abd,bd,bdm,bdmqst,bdmqst,bdqsmt,bdqnsmt,cdqnsmte,cdpqnmte
A=eb/d A! m@5 B%prt B! A=cd/_ n@2 n@2 n@0 A! A~ m@6 n@7|ebd,ebdm,ebdmprt,ebndmprt,ebndmprt,nebdmprt,nmprtcd,nmprt,nprtm,prtmn
A=abe A! B=r m@8 A=abde A! A=ebac A! A=cde m@- B! A!|abe,abem,abdem,embac,ebac,ebacr,crde
A%d A! B=prst m@0 n@8 A~ B!|d,md,mdn,mn,mnprst
B=qr B! n@2 B=pqrst B! m@7 m@8|qr,qrn,pqrnst,pqrnstm,pqrnstm
B=pt/_ B! B=sqrp/_ n@2 B! B=_/pqst B=r/t A=_/abc A! B!|pt,ptn,sqrpn,sqrpnabc,rnabct
B=rqp B! B=tr B! A%dbc n@3 m@6 A! m@3|rqp,tr,trn,trnm,trnmdbc,trnmdbc
A=_/cdab A! n@- m@6 m@-|cdab,cdab,cdabm,cdab
A%cd A! n@8 m@- m@7 B=qrs A%bcde n@6 n@8 B! A!|cd,cdn,cdn,cdnm,cdmn,cdmn,cdmnqrs,bcmnqrsde
A=acde A! A=bec A~ B=qt n@- B! n@2 B=pstqr B!|acde,_,_,qt,qtn,pstnqr
B=pqrst B! B=prst A?abcde n@3 n@2 A?aed B! A?acde A!|pqrst,pqrnst,pqnrst,pnrst,pnrst
A=ceab A! B%pqrst B%rps m@- B! m@8 A=abcde A! A?ad B%pqrst A! B!|ceab,ceab,ceabrps,ceabrpsm,abrpsmcde,rpsm,pqrmst
B=pqrst B! B=pqrs A%abd m@1 B~ A! m@0 n@1 A~|pqrst,pmqrst,m,mabd,mabd,mnabd,mn
A%de A! m@5 B=- B! B=tp A%dbcae B! m@3 n@- n@3 A!|de,dem,dem,demtp,detmp,detmp,detnmp,dbtnmpcae
A=_/eca A! A=de/acb B=pqrst/_ A?adeb A! B=pq/rt B! B=pqrs/t B!|eca,_,pqrt,pqtrs
B=rsp B! A=eadc A! n@1 B=sr B!|rsp,rspeadc,rnspeadc,nseadcr
B=pqst B! A=bcaed A! n@- A=cdeab A!|pqst,pqstbcaed,pqstbcaed,pqstcdeab
A=ad/e A! A~ n@4 B%qrst B!|ade,_,n,nqrst
B%prst B! m@2 A=abcde B%prqst A! B!|prst,prmst,prmstabcde,prmqsabcdet
A=- A! B=spt B! B=prst A=_/bce n@4 B! A!|_,spt,sptn,prstn,prstnbce
A%dbe A! m@4 A%abcde m@8 B=- A! B!|dbe,dbem,dbem,abcmde,abcmde
B=qrt B! A=abce B~ n@8 A=- m@- n@6 n@4 A!|qrt,_,n,n,n,n,n
B=rsq B! B=pqst A%bde A! B! A%cbad m@8 B=- B! A!|rsq,rsqbde,pqbdest,pqbdestm,bdem,cbamd
A=abcd A! m@8 B%pqrs B%srqp n@5 m@- A=adbec m@8 n@- A! B!|abcd,abcdm,abcdmn,abcdn,abcdnm,abcdm,admbec,admbecsrqp
A=de A! B%pt A~ B! m@8|de,_,pt,ptm
B%ts B! B~ m@-|ts,_,_
B=- B! A=_/ace A=- B=rqtp m@7 B! A=bcd/e n@5 n@0 B?qst A! B!|_,m,mrqtp,mrqtpn,nmrqtp,nmrqtpbcde,nmbcde
A%acd A! m@8 n@6 B%pqrst n@4 B!|acd,acdm,acdmn,acdmn,acdmnpqrst
A=cda A! m@3 B=pqrt B! A=cd B~ A!|cda,cdam,cdampqrt,cdam,cdm
B=pqr B! A%adcb B=- B=rqt B! A!|pqr,rqt,rqtadcb
A%cde A! B=qrst m@- m@7 B! A%e A! B~ A%ac A!|cde,cde,cdem,cdemqrst,emqrst,em,amc
A=bcde A! A=abcde B=tpqr/_ A=cde n@1 B! n@1 c> B=qrt/_ B! A!|bcde,bncde,bncdetpqr,bncdetpqr,bndetpqr,bndeqrt,ndeqrt
B%prt B! B%pqs A=- n@3 A! B! A~ n@6 n@0 B%qtp B!|prt,prtn,prtn,pqsn,pqsn,pqsn,npqs,nqtp
A%cdeba A! B=p/qrst A%abc n@1 n@5 B! n@3 B=pt/q m@- m@- B! A!|cdeba,cndeba,cdeban,cdebanpqrst,cdenbapqrst,cdenbapqrst,cdenbapqrst,cdenbapqt,abcnpqt
A=e/dcab A! A=aecb/_ A! A=c/adb m@5 B=qstr A! B!|edcab,aecb,aecbm,cmadb,cmadbqstr
B%qsrpt B! A%b A! A%aec n@8 m@- B%rtqps B! A!|qsrpt,qsrptb,qsrptbn,qsrptbn,rtqpsbn,rtqpsanec
B%pst B! B%pqrst n@- n@8 B%tprqs m@2 m@3 B%pqtr A=_/abd n@8 m@- B! A!|pst,pst,pstn,psmtn,pstmn,pstmn,pstn,pqtnr,pqtnrabd
B?pqrst B! m@4 n@7 B=pqt n@- A=eb/_ B! A! m@- B~|_,m,mn,m,mpqt,mpqteb,pqteb,eb
A%acb A! B=pqrst/_ A%abde m@2 n@- B! A!|acb,acmb,acmb,acmbpqrst,abmdpqrste
A?ca A! m@8 n@4 A=- A~ B=s/r B!|_,m,mn,mn,mnsr
A=acde A! A=abce B?prst A! B! m@1 B=pqr A=eb A=- A! B!|acde,abce,abce,ambce,m,mpqr
A=dea A! B%qtspr A=cd n@0 A! n@5 B!|dea,ndea,ncd,cdn,cdnqtspr
B=_/prs B! n@8 B=q/_ n@5 m@2 B!|prs,prsn,prsn,prmsn,mnq
A%aec A! A%abde A! B%pqt B! A%cade A!|aec,abde,abdepqt,cadepqt
A=cbae A! B=rsq A=acd B! A?bcde B=- n@8 A! B!|cbae,cbaersq,cbaersqn,rsqn,n
A=abcde A! n@- B=sqt A=abde B! m@7 m@- A! m@0 n@1 A=abde A!|abcde,abcde,abcdesqt,abcdesqmt,abcdesqt,abdesqt,mabdesqt,mnabdesqt,mnabdesqt
A=a/cde A! A=ecab/_ m@5 B=rst A! n@5 B! B=rqs n@1 n@7 B!|acde,acdem,ecamb,ecambn,ecambnrst,encambrst,ecambrsnt,ecambrqsn
A=acd A! A~ B%_ B%pr B! B%pqrs B!|acd,_,pr,pqrs
A=_/abce A! m@0 B=pqrs A=ca/db A~ B=rtp B=rp B!|abce,mabce,m,mrp
A%a A! B=_/qt A%abde m@- n@4 A! A%adbec B! A! A%bcd A!|a,a,an,anbde,anbdeqt,andbeqtc,bncdqt
B%pqst B! n@4 A=- n@8 B%qrt n@5 B! A!|pqst,pqstn,pqstn,pqstn,qrtn,qrtn
B=rt B! B~ A=abe A=bcd A!|rt,_,bcd
A=daebc A! B%pts m@4 m@5 A=cea A=deba B! A!|daebc,daebmc,daebcm,daebcmpts,debmptsa
A%adeb A! B=prs B=pqrt A%ecda B?sqtr B! A!|adeb,adeb,ecda
A=ebda A! B=tsp n@6 B! B=qsrt B!|ebda,ebdan,ebdantsp,ebdanqsrt
A=_/abe A! A=bec/a n@- n@0 m@2 B%qrt n@0 B! A!|abe,abe,nabe,nambe,nambe,nambeqrt,namqrtbec
B%tsrq B! B%tsr B! m@3 B%qpt A=abc B! A!|tsrq,tsr,tsrm,qptm,qptmabc
B=qst/r B! B=t/rps B! n@- A?abcde A! n@-|qstr,trps,trps,trps,trps
A=bd/ca A! A?ade A~ n@1 B=prst B!|bdca,_,n,nprst
A=ad/cb A! A=_/adeb B=- m@0 A! A?ab A! B!|adcb,madcb,madeb,m,m
A=abde A! A=ceda B%pstqr A! A=abde A! B!|abde,ceda,abde,abdepstqr
B%stqp B! A=ae/c m@- B%srt A! B! B%psqt B! m@8|stqp,stqp,stqpaec,srtaec,psqaect,psqaectm
B?trs B! B?tspq B~ A=e/bd m@- m@0 A!|_,_,_,m,mebd
B=tsrp B! B=qrp m@0 B! A%abd A! B=pqrt n@0 B! A%cdea m@6 A%abcde A!|tsrp,mtsrp,mqrp,mqrpabd,nmqrpabd,nmpabdqrt,npabdqmrt,npabcqmrtde
A=abde A! A~ n@3|abde,_,n
B=prst B! A%abce m@3 n@8 n@3 n@4 A!|prst,prsmt,prsmtn,prsnmt,prsmnt,prsmntabce
A%cd A! n@3 n@- B=qr/s B=pq/rt A%ebdc B=_/rs c> A! n@3 B=prs/t B!|cd,cdn,cd,d,bdc,bdcn,bdcnprst
A=- A! B=_/trq B! m@- A=c A!|_,trq,trq,trqc
A=cde A! n@3 A=- B?qpst m@- n@8 B! A!|cde,cden,cden,cden,cden,n
A=abde A! m@5 A=ab B=p/rt B?ps B! A!|abde,abdem,abdem,abm
B=tpqr B! A=acde n@- m@5 A! B~|tpqr,tpqr,tpqrm,tpqrmacde,macde
A%b A! A%abcd n@1 m@- B=pqrst A! B!|b,bn,bn,anbcd,anbcdpqrst
B=_/st B! B=prqs/_ A=ce A=bcde n@7 A! A=c A~ n@- B!|st,stn,stnbcde,stn,st,prqs
B%tpr B! A%abcd n@8 B%pst B%qr A! B!|tpr,tprn,tprnabcd,qrnabcd
A%c A! A%aebd A! A~ B%qrt B! B~|c,aebd,_,qrt,_
B%rt B! n@3 B%prt A?ce A=- A! B!|rt,rtn,rtn,prnt
B?rt B! B=_/pqs B! n@0 B=tp/s B!|_,pqs,npqs,nstp
B%pqrs B! m@- m@0 n@1 A%ae m@6 B%qtrs A%abce B%pqst B! A!|pqrs,pqrs,mpqrs,mnpqrs,npqrsm,npqstm,npqstmabce
B=prst B! n@- B=pqrt m@7 B! A=de B=qs A=bcd B! A! B=qrst B!|prst,prst,prstm,pqrtm,qms,qmsbcd,qmrsbcdt
A%bde A! B=rqpts A%bce m@6 A! m@4 A%ace B=- A! B!|bde,bdem,bcem,bcem,acem,acem
A%be A! B%qtrps B%pqs B! B%srq B~ m@- A?c A! m@- m@6|be,bepqs,be,be,_,_,m
B=srpq B! n@1 m@- n@- B~ A%bcde A%abe A!|srpq,snrpq,snrpq,srpq,_,abe
B=pqr B! n@4 n@- B=qr m@6 A=bce A! B!|pqr,pqrn,pqr,pqrm,pqrmbce,qrmbce
B=pqrst B! A=bae m@7 A=ad B=qp A=ade A! n@3 B=rps m@3 B!|pqrst,pqrstm,pqrstmade,pqrnstmade,pqrmnstade,rmnpsade
B?pqst B! A=dec A=bcd m@4 B~ n@7 n@2 A=ceb A?cde A!|_,m,m,mn,mn,mn
A=bec A! B%pqrt n@5 A=- B! A=ce B%prs B%sqtr n@1 m@- A~ B!|bec,becn,becnpqrt,bnecpqrt,bnecpqrt,npqrt,nsqtr
B=st B! m@3 A=_/ce A! m@- A=c/ae m@6 A=abd/_ A!|st,stm,stmce,stce,stcem,stmabd
A=badec A! m@3 n@6 m@7 B=qp B!|badec,badmec,badmecn,badecnm,badecnmqp
A=abd A! n@8 A=dac A! n@1 B=t/prq A=eadcb A?bc A=- B! A!|abd,abdn,dnac,dnac,dnactprq,ntprq
A=edc A! n@5 B=qr/st A=acb A! A=bcd m@- B! A! A=abcd A!|edc,edcn,acnb,acnb,acnbqrst,nbqrstcd,nabqrstcd
B=st B! B=pqt m@3 B~ m@6 m@3|st,stm,m,m,m
B=rqst B! B=prqs A=abc/_ A?bcdea A! B~|rqst,rqst,_
A=_/abcd A! A=b/_ A! n@4 A=_/a B%r B! B%pqr A! B!|abcd,b,bn,bnr,nra,npaqr
A=- A! A=ce m@- B%rt B%ptqs A! B!|_,_,ce,ceptqs
B=_/sp B! B=- B=_/spqrt m@3 A=_/acde B! A! m@- m@8 A=ab/_ A!|sp,spm,spmqrt,spmqrtacde,spqrtacde,spqrtacdme,spqrtmab
B=_/qsrp B! A?bc A! A=cebad B=prq/s A! A=aeb n@7 B! A!|qsrp,qsrp,qsrpcebad,qsrpcebnad,scebnadprq,snaprqeb
B=t/rqs B! m@3 B?qtrs n@0 B~ m@- A=abcde A!|trqs,trqms,ntrqms,nm,n,nabcde
B=psq B! B=rtsp A=d n@7 B! B=- B! n@4 A!|psq,psqn,rtsnp,n,n,nd
B=pst B! B=pqr A=bcde B=qsrp B! B=tpqsr n@0 A! B!|pst,qsrp,nqsrp,nqsrpbcde,ntpbcdeqsr
A=baed/_ A! m@6 A=c/de m@8 B=tqrs A! B! A?eb A!|baed,baedm,baedm,mcde,mcdetqrs,mtqrs
A%abc A! m@- B=_/p n@0 A%abe B! B~ A%cbea m@2 A!|abc,abc,nabc,nabcp,nabc,nambc,ncmbea
A=ab/cde A! n@6 A=abd/e B=sqtr A=b/acd m@2 m@- A~ m@2 m@3 B!|abcde,abcden,abmcden,abcden,n,nm,nm,nmsqtr
B%qrst B! B~ A=acde A! n@3|qrst,_,acde,acdne
B=- B! m@- B=p/_ A%abcde A%adbe A%cde B! n@6 A!|_,_,p,pn,pncde
B=pqt B! n@6 n@6 B~ A=abcd A! m@5|pqt,pqtn,pqtn,n,nabcd,nabcdm
B=spr B! B=- B!|spr,_
A=ac/d A! A=ab/cd A~ m@5 B=- n@1 B=trps B=pqrt B!|acd,_,m,mn,mnpqrt
A%abc A! A%bc A~ n@- B%rsqp B!|abc,_,_,rsqp
A?bedc A! m@2 A~ B%tpqr B%pqrs m@- B!|_,m,m,_,pqrs
B=pqrst B! A=deab m@0 n@6 n@- A! A=dab A!|pqrst,mpqrst,mpqrstn,mpqrst,mpqrstdeab,mpqrstdab
B=pqrs B! n@- B~ A=dea A!|pqrs,pqrs,_,dea
B=pqtr B! A=acde A=abce B~ m@7 A! A=cdea A!|pqtr,_,m,mabce,mcdea
B=pqst B! A%abd B=tsrqp A%acd A! B! B=- A~ n@5 B?pqrt B!|pqst,pqstacd,tacdsrqp,tsrqp,tsrqpn,n
A=_/acdb A! n@0 A~ B%rst B! B%pq B%psr B!|acdb,nacdb,n,nrst,npsr
A=b A! B=rp B! A=abcde m@0 m@5 B=sqp B=rt B! A!|b,brp,mbrp,brpm,brmt,abrmtcde
A%be A! B=pqrt A%ec n@8 B! n@2 A! B=tqr B! n@5|be,ben,benpqrt,benpqrt,ecnpqrt,ecntqr,ectqrn
B=qtrs B! B=pqst A%adcb n@0 A! B~ A%caedb m@3 A! A%dca m@7 A!|qtrs,nqtrs,nqtrsadcb,nadcb,nadmcb,ncamedb,ncaedbm,ndcam
B%pqt B! A?be A! n@2 n@3 B%pqrs A%abde A! B!|pqt,pqt,pqnt,pqtn,pqtnabde,pqrnabdes
A=dac A! B=pr A=ceab A! B=qrst A=acd B=pqrt B! A! n@- n@1|dac,ceab,ceabpqrt,apqrtcd,apqrtcd,anpqrtcd
A=bcde/_ A! B=qr/t B=tr/sp m@0 B! n@6 n@4 m@3|bcde,mbcde,mbcdetrsp,mbcdetnrsp,mbcdnetrsp,bcdmnetrsp
B=q/sp B! B=_/prs B! n@8 n@7 B=_/pts A=acde A! B!|qsp,prs,prsn,prsn,prsnacde,ptsnacde
A=abec A! m@5 B%pqrst B! B%pqrst A~ B!|abec,abecm,abecmpqrst,mpqrst,mpqrst
B=prst B! m@3 B~ n@- A%bce A! m@- n@-|prst,prsmt,m,m,mbce,bce,bce
A=a A! B=qs/t B=pqs/t B! B~ A=abcd A~|a,apqst,a,_
B%pqst B! B~ n@5|pqst,_,n
B=qr/_ B! A%eba m@6 A%ecba n@5 B=_/pqst m@0 A! A%abcd A! B!|qr,qrm,qrmn,mqrn,mqrnecba,mqrnabcd,mnabcdpqst
B=pqrst B! A=ade A! A=abcd B=prst A~ m@0 B=pst B=pqrs B!|pqrst,pqrstade,pqrst,mpqrst,mpqrs
B=_/prt B! B=_/prst n@3 B! n@4 B=- m@- B!|prt,prtn,prstn,prstn,prstn,n
B=pq/rt B! A%caebd n@7 B=- B?prt B! A!|pqrt,pqrtn,n,ncaebd
A=e/b A! m@- A?cbd B%rp n@1 A! B!|eb,eb,enb,n,nrp
A=bcd A! n@0 n@2 B=tq/_ A~ B!|bcd,nbcd,bcnd,n,ntq
B%rp B! B%srpq m@5 A?abce n@0 n@6 n@- B! B%pqrs B! A=bca A!|rp,rpm,nrpm,rpmn,rpm,srmpq,pqmrs,pqmrsbca
B%trqs B! B%pqrs n@- A%abcde A! A%cade A! B!|trqs,trqs,trqsabcde,trqscade,pqrscade
B%qr B! A%bcd A! m@1 B%qst m@0 A%bcde B! d> B~ A!|qr,qrbcd,qmrbcd,mqrbcd,mqsbcdt,mqsbct,mbc,mbce
B=rt B! A%cde A! A%abd B?rpsq A! B!|rt,rtcde,rtabd,abd
B=pqrs/t B! m@5 B=- m@7 n@- B=_/rqt B!|pqrst,pqrstm,pqrstm,pqrstm,rqtm
B%pqr B! B%rst A=eca A=ac A! B! A?badc n@- n@4 A!|pqr,pqrac,rstac,rstac,rstanc,rstn
A?bcde A! A=ce/b B=pqs A=bed/ac B! n@2 A!|_,pqs,pqns,pqnsbedac
A=c/de A! m@- A=- n@- A~ B=_/q B!|cde,cde,cde,_,q
B=rqs B! B=p A=- A=dcbe B! A! B=rts n@8 B! A=abcde B=pqs B=tpqs B! A!|rqs,p,pdcbe,pdcben,dcbenrts,dcbentpqs,abcdentpqs
A=bcde A! A=bce A! A=dcb A! A=de A!|bcde,bce,dcb,de
A=de/ba A! B?qr n@1 m@4 A=_/cad B! e@7 A!|deba,dneba,dnebma,dnebma,dnbmae,nmcad
A=abcde A! m@- A=edac B=pq/st A! A~ B! B~ m@4|abcde,abcde,edac,_,pqst,_,m
A=bd A! B%rt B! B%pqrs A=abe A! B!|bd,bdrt,abrte,abpqers
A?ecd A! A=edac A! B=prst B=pqrt n@- A=becad A! B!|_,edac,edac,becad,becadpqrt
B%qp B! B~ m@8 n@8 n@- A?ead A!|qp,_,m,mn,m,m
A=ebac A! B=psq A=abde A! B! B=qpr A=e n@0 A! B!|ebac,abde,abdepsq,nabdepsq,nepsq,neqpr
B=qrst B! B=pqrst B! A=decb A=acd n@8 n@7 A=ecbda A! A=abcde m@6 A!|qrst,pqrst,pqrstn,pqrstn,pqrstnecbda,pqrstnmecbda,pqrstnmabcde
B%pqts B! B%qst n@6 B! B~ m@0|pqts,pqtsn,qstn,n,mn
B%p B! B?qst A=- B! A!|p,_,_
A=ac A! A=cb A! B=- A=abcd A! B!|ac,cb,abcd,abcd
B%pqt B! m@- B%_ B! B%ps B!|pqt,pqt,_,ps
B%trsp B! n@0 B%pqrt n@- B!|trsp,ntrsp,trsp,pqrt
B=tps B! A%d m@2 A!|tps,tpms,tpmsd
A=_/be A! B%pqrst n@3 A=bcd/_ A! B!|be,ben,nbcd,nbcdpqrst
B=pq/rst B! B=- B=t/s s> A%ade A! A%bda A! B!|pqrst,pqrt,pqrtade,pqrtbda,bdat
B%sqt B! B%qs B%pqrs t> n@- A%cdb B%pqrs A! B!|sqt,sq,sq,sqcdb,pqcdbs
A=abcde A! n@6 m@7 A=abe m@- e@1 n@5 m@- B=t/rsq A=a A! B!|abcde,abcden,abcdenm,abcden,aebcdn,aebcdn,aebcdn,an,antrsq
A=dcea/b A! m@7 B%rt B! B?rtp B!|dceab,dceabm,dceabmrt,dceabm
B%tprsq B! m@2 B?t m@- B%s t@1 A=cdab B%trpq n@1 A! B!|tprsq,tpmrsq,tprsq,ptrsq,pntrsq,pntrsqcdab,rntpqcdab
A%be A! m@- A%abdc m@- A! B%rs m@3 B%qrs n@7 B%pqrt B!|be,be,be,abdc,abdmc,abdmcn,abdmcnpqrt
A=acd A! B?rtsqp A=acd d@6 A! B!|acd,acd,acd,acd
A%acd A! A%beca B=qrp B=tqsp B! B=pq A! A%be B! A!|acd,acdtqsp,bectqspa,becpaq,bepq
B=_/pst B! m@- B=r/s B! A=a/e A!|pst,pst,sr,srae
A%abcd A! m@1 A~ m@7 B?q B!|abcd,ambcd,m,m,m
A?abe A! m@5 A=ebdc/_ m@5 A! B=- A=ab/e A! A=abcd/_ A=de/_ B=qtps A! B!|_,m,m,mebdc,mabe,mde,mdeqtps
B=s/pqr B! B=pq/t m@7 B! m@2 A=abde A! B=- B! A?bc B=rs/t B! A!|spqr,spqrm,mpqt,pqmt,pqmtabde,mabde,mabderst,mrst
B=rq/p B! B=sp/q B! B~ m@1 n@6|rqp,spq,_,m,mn
B=rpqt B! B=s A=_/bcde A! A=b/cde B! c> B?pqrs m@5 B! A!|rpqt,rpqtbcde,bcdes,bdes,bdesm,bdem,demb
B=qp/t B! B=pqs/_ A=- B! n@4 A!|qpt,pqs,pqsn,pqsn
B=pqr B! B~ A=ac/de A=ae/bc A!|pqr,_,aebc
B?pqs B! A?d A! B=_/prs A~ B!|_,_,_,prs
B%prst B! m@- m@3 B%pqrt B! A=bed A!|prst,prst,prsmt,pqrmt,pqrmtbed
A%adbec A! B%qs m@1 B! m@6|adbec,amdbec,amdbecqs,adbecqms
B=pqrst/_ B! A=acebd A?abcd B=p/q B! A! A=cae A!|pqrst,pq,pq,pqcae
A=adbe A! m@3 B=qrs B! n@3 A~ B~ n@7|adbe,adbme,adbmeqrs,adbnmeqrs,nmqrs,nm,mn
B%pqrst B! A%dcb n@3 A! A%bec n@- B%pqrs d@3 A~ B!|pqrst,pqrnst,pqrnstdcb,pqrstdcb,pqrdstcb,pqrst,pqrs
A=abc/de A! B=t/p m@0 B=_/psqr A=bde/_ A?abcde A! B! B=_/qrs A~ B!|abcde,mabcde,m,mpsqr,mpsqr,mqrs
A%cbda A! m@- m@5 m@2|cbda,cbda,cbdam,cbmda
B=p/qt B! m@5 m@- A=bcde A! A=ace A=- B=- B! A!|pqt,pqtm,pqt,pqtbcde,bcde,_
A=acde A! A=bae A! n@7 B%qrst B!|acde,bae,baen,baenqrst
A%dba A! m@6 B=pr/t n@- A%cbde A! B! A%bde A! A%bacde m@5 A!|dba,dbam,dbam,cbdme,cbdmeprt,bdemprt,bdeprmt,bacprmtde
A=abde A! B=pqrs A~ n@6 m@0 B=pqrst n@1 B!|abde,_,n,mn,mn,mnpqrst
A=a/bde A! A=a/de A=cd/e n@5 B%q A! B!|abde,abden,encd,encdq
B=rt B! B=rstqp B!|rt,rstqp
B%prst B! B%rsq n@- B~ A=acde m@6 A!|prst,prst,_,m,macde
A=ab/cde A! n@1 m@6 A=_/debac A~ n@-|abcde,anbcde,anbcdem,nm,m
A=ace/_ A! A~ B=srqt m@1 B! m@0|ace,_,m,msrqt,msrqt
B=r B! m@8 B=tpr B! A%bac B=rspq A! B!|r,rm,tprm,tprmbac,rmbacspq
B=- B! m@5 B~ A=ecb/_ A!|_,m,m,mecb
B=q/rst B! B=pqr/st B=tsr/_ m@7 B! m@1 A=dcb B=q/t B! A!|qrst,qrstm,mtsr,tmsr,mqt,mqtdcb
A=abce A! m@8 m@3 A=bcdae B=qrst B! A!|abce,abcem,abcme,abcmeqrst,bcmdaeqrst
A=a A! A?cbe B=tsrp n@5 n@0 n@- A! n@- B! A~|a,an,na,a,_,_,tsrp,tsrp
B=rtqps B! B=qpr A=c/ae B=tps B! A!|rtqps,tps,tpscae
B=- B! B=pq A=b/de m@3 A! n@4 A?ead B! A!|_,m,mbde,mbden,mbdenpq,mnpq
A?bcd A! B=- B! B~ A~|_,_,_,_
A%abde A! A%abde B=- A! B=qps B!|abde,abde,abdeqps
B=_/pq B! n@5 n@3 A%acde A%be B=_/qr B! A!|pq,pqn,pqn,qnr,qnrbe
A=bed A! n@3 A=cd A! n@1 B=qstrp m@4 n@1 B!|bed,bedn,cdn,cnd,cndm,cndm,cndmqstrp
B=rt B! n@8 B=tq A=abde n@- B=prtq A! B!|rt,rtn,rt,rtabde,prtabdeq
A=ac/_ A! B=sp/_ A?acde A=bedc/_ A=bdca/e n@6 B=p/qst A~ B!|ac,acn,n,npqst
A=- A! A~ B?rpqt n@8 B!|_,_,n,n
B=pqr/s B! B=tq/prs B! B=st/pq m@2 B! A=bde A!|pqrs,tqprs,tqmprs,stmpq,stmpqbde
A%abce A! A%abcd A! n@6 B=st A%aedb A! B!|abce,abcd,abcdn,aedbn,aedbnst
B=rst B! n@- A=acd n@0 B=pqrst B! B=rtp B! A!|rst,rst,nrst,npqrst,nrtp,nrtpacd
A%dabce A! B=srqp A%cbe m@6 m@- A! B!|dabce,dabcem,dabce,cbe,cbesrqp
B%p B! A%cbead A! B%qt A~ B%prst B%qprs B!|p,pcbead,p,qprs
B%srpq B! n@- A=abcd B%spq B! m@2 A!|srpq,srpq,spq,spmq,spmqabcd
A=acde A! A=eab A~ n@- n@6 B=prst B!|acde,_,_,n,nprst
A%bce A! B=- B!|bce,bce
B%pts B! B%pqrst n@8 m@1 A%adcb n@- n@- B~ A! A%db A!|pts,ptsn,pmtsn,pmts,pmts,m,madcb,mdb
B%pt B! A=daceb B%prst A! B~ m@- m@- A~|pt,ptdaceb,daceb,daceb,daceb,_
B?stqrp B! B%t B! B%pr B! B?rstq A=dc n@8 B! m@7 B%pqrs A! B!|_,t,pr,prn,n,nm,nmdc,nmdcpqrs
B=ptqs B! B~ m@7 A=- A! A=abd A=bce n@- A!|ptqs,_,m,m,m,mbce
B%qst B! n@5 B%qpsrt n@7 A=ad B~ A=bdac m@8 A!|qst,qstn,qstn,n,nm,nmbdac
B%qrt B! B%pq B! B?pqrst n@1 B!|qrt,pq,pnq,n
A=- A! m@0 B=- A?c B=_/prst B! n@7 B=pq/rs A=- B! A!|_,m,mprst,mprstn,mrsnpq,mrsnpq
B=_/tqr B! B=_/pqst n@- n@2 m@- B! B=_/pt B!|tqr,tqr,tqnr,tqnr,pqnst,pnt
A=a/c A! n@8 A=abc/d B=- A! B!|ac,acn,anbcd,anbcd
B%pstq B! A=abcd A! B%pqst m@7 n@- B! B%tsr B! n@3 n@6|pstq,pstqabcd,pstqabcmd,pstqabcmd,pqstabcmd,tsrabcmd,tsrnabcmd,tsrabcnmd
B%pqtr B! m@5 B%ptr B! B%ts A=cdbea B! m@0 B%pqrs m@2 s> B! A!|pqtr,pqtrm,ptrm,tsm,mts,tsm,tm,pmrs,pmrscdbea
A=da/b A! A=a/bd A! n@6 A~ B=prst B!|dab,abd,abdn,n,nprst
A%abe A! A%ce m@8 A%d e@6 B=tsqrp B! B=srtqp B! A!|abe,abem,abme,abmetsqrp,abmesrtqp,dmsrtqp
A=eadbc A! A=bcd B=prs B! e@1 A!|eadbc,eadbcprs,aedbcprs,bcprsd
A=abcd A! n@- B%rst B! B~|abcd,abcd,abcdrst,abcd
B%rsq B! A=abcde A! n@- A=e n@- B%qrt B%tqpsr B! m@2 A!|rsq,rsqabcde,rsqabcde,rsqabcde,tqpabcdesr,tqmpabcdesr,tqmpesr
B=pqrs B! m@0 B=tr B! m@- B?qptrs B!|pqrs,mpqrs,mtr,tr,_
B%ptr B! A=badc B?srqt A! B%qrs p> B!|ptr,ptrbadc,trbadc,rsbadc
B=- B! B~ A%cea m@8 m@2 A! A%c A!|_,_,m,m,mcea,mc
A%ade A! A%deb A! B%pqrst A%bcd B! A~ m@6 n@- m@-|ade,deb,debpqrst,pqrst,pqrstm,pqrstm,pqrst
A%dca A! A~ B=- m@4 B!|dca,_,m,m
A=eb A! n@1 A=bc B%pqr A! B!|eb,enb,nbc,nbcpqr
A=caed A! n@2 B=- n@- A~ B!|caed,caned,caed,_,_
B=qpr B! B=qrst n@1 n@- B! n@- B=rqps m@4 B!|qpr,qnpr,qpr,qrst,qrst,qrstm,rqpsm
B%qtsp B! A=e/da B~ A=ade/_ A! A?acde m@- A!|qtsp,_,ade,ade,_
A=abe A! A=bcde n@0 m@2 m@- b> m@- A!|abe,nabe,nambe,nabe,nae,nae,ncde
A=a/cd A! m@- n@- B=rst A?cb A=a/bcde B! A!|acd,acd,acd,acdrst,abcdrste
B%qts B! A=eb A! A=abe A!|qts,qtseb,qtsabe
B=qsrt B! B=tspq B~ A=- A!|qsrt,_,_
A=bcd A! A?ca m@2 A=- B=rt/pq A! B!|bcd,bcmd,m,mrtpq
B=rs B! B=ptr B=rtqsp A%c n@0 B! A!|rs,nrs,nrtqsp,nrtqspc
A=de A! n@6 A=acde A! B=prt m@7 m@6 A~ B!|de,den,acden,acdenm,acdenm,nm,nmprt
B=_/pqrs B! n@1 B=q/_ A%aebdc n@8 A! B!|pqrs,pnqrs,pqrsn,pqrsnaebdc,naebdcq
B?tsqr B! A=abce m@6 B=r m@6 B! A! B=spqrt m@- A=a B~ A!|_,m,m,mr,mrabce,rabce,abce,a
B=p/qst B! m@0 B=p/sqr B=pqs/t B!|pqst,mpqst,mptqs
B=tprs B! B=qptsr s> n@3 B=pqrst B!|tprs,tpr,tprn,pqrnt
B=rpts B! n@- n@- m@0|rpts,rpts,rpts,mrpts
A=acde A! B=rpst A=eab B! n@- A!|acde,acderpst,acderpst,erpstab
A%bdeac A! A%e m@2 m@2 B=_/sr A! B!|bdeac,bdmeac,bdmeac,em,emsr
B=ts B! B=rst m@6 A=bda A! A=ce A~ m@- B!|ts,tsm,tsmbda,tsm,ts,rst
A%cde A! A%abce B?qrs B! A!|cde,cde,abce
A=bd A! n@8 A?c B=spq A=bcde B! n@2 m@- A=acde n@- A!|bd,bdn,bdnspq,bdnspq,bdnspq,bdspq,acdspqe
A=- A! B=t A~ n@8 B!|_,_,n,nt
B%pqs B! B~ A=d A!|pqs,_,d
A%cde A! n@8 A?ade n@2 A!|cde,cden,cdne,n
B=qrs B! A=ace/_ m@7 B~ A!|qrs,qrsm,m,mace
B=qrst B! B=qst B! n@- A%abcde A!|qrst,qst,qst,qstabcde
B=pq/rst B! A?abe B=_/pqrst B! n@1 A!|pqrst,pqrst,pnqrst,pnqrst
A=be A! A~ m@5 n@5 m@1 m@5 n@6|be,_,m,mn,nm,nm,mn
B?pqst B! A=bec m@8 n@- A=bde A!|_,m,m,mbde
A%acb A! n@6 A%aebc m@- A! n@1 n@7 A%ecba a@1 B=q/rt A! B!|acb,acbn,acbn,aebnc,anebc,aebcn,eabcn,ceban,cebanqrt
B=sqpr B! A=cdeb B=pst A?acd m@- B~ m@- m@0 A!|sqpr,sqpr,_,_,m,m
A=- A! m@3 B%qrs A=aecbd m@3 n@0 m@5 A~ B!|_,m,m,nm,nm,nm,nmqrs
A%ca A! A%dacb B%rtqs B! m@- A!|ca,cartqs,cartqs,dartqscb
B=trsq B! B=qspt n@8 A=ce n@7 n@7 A! A=c B! A!|trsq,trsqn,trsqn,trsqn,trsqnce,qncespt,qncspt
A=_/eca A! n@- A=e/d m@7 m@2 a@4 B=s m@- n@6 A~ B!|eca,eca,ecam,ecma,ecma,eca,ecan,n,ns
A=abde/_ A! n@4 B=- B=pqrs/_ A=e/ba B?sptr m@- A! B!|abde,abden,abden,enba,enba
B=sqrtp B! B=qtprs m@- B! A=_/bcd B=rspt B! A!|sqrtp,sqrtp,qtprs,rspt,rsptbcd
B=pqrs B! B=rt m@- B! A=abc A!|pqrs,pqrs,rt,rtabc
A%abc A! A%bcde A! B%s A%bcde B! A%ecbd e> A!|abc,bcde,bcdes,bcds,ecbs
B?pqrst B! A=dba n@8 A=aed B=rtqs B=prst n@8 n@- m@1 A! B!|_,n,n,_,m,maed,maedprst
B=_/qst B! A=bac A=bde B=p/qrst A! A=ad B=p/rt A! B!|qst,qstbde,qstad,rtadp
A=_/dba A! A=ac/e B%psqt B! A~|dba,dbapsqt,psqt
A?adec A! m@- A=- B=pq B! B=rt n@1 A=bd A! B!|_,_,pq,pnq,pnqbd,nbdrt
B=rst B! B=sqp B=pqs B! B=tpr B! A=bcde B=q A! m@8 B!|rst,pqs,tpr,tprbcde,tprbcdem,bcdemq
B%prt B! m@0 A%ad n@5 A!|prt,mprt,mprtn,mprtnad
A=b/e A! B=rt/_ B! B=spqr/t A=_/ade B! A!|be,bert,bespqrt,adespqrt
B=- B! B=qrst B~ m@7|_,_,m
A?bde A! A%abcd A! n@6 n@6 A%bdac A!|_,abcd,abcdn,abcdn,bdacn
A%cbead A! m@- B=_/pqrst A~ B=_/prt B!|cbead,cbead,_,prt
A=dbac A! A=acde B=- B=qt n@- B! A~ B=srt B=- B!|dbac,dbac,dbacqt,qt,_
A%ace A! B%pst m@0 A%aeb A! m@- B!|ace,mace,maeb,aeb,aebpst
A=cde A! B%pqrst A~ B%sp B!|cde,_,sp
B=qpst/r B! n@2 B=pqr/s B! B=q/rps A=_/bcde B~ n@8 A!|qpstr,qpnstr,pnqrs,n,n,nbcde
A=ade A! A~ n@7|ade,_,n
A=- A! B=pqrst m@0 B! m@0 A=_/eba B=prt A! A=ba/_ B! A!|_,m,mpqrst,mpqrst,mpqrsteba,mprteba,mprtba
B=rpt B! m@- B=qrs B! A%acde m@6 m@4 A!|rpt,rpt,qrs,qrsm,qrsm,qrsmacde
A=a/bce A! A=- A~ B%pqs n@0 n@4 B!|abce,_,n,n,npqs
B=pst B! B=pqr A=ec p@7 p@2 A=ad A=edba A! A~ B!|pst,stp,stp,stpedba,stp,pqr
A=- A! A=bcaed A=deac A! m@6 n@1 A=abcd n@7 A!|_,deac,deacm,dneacm,deacmn,abcmnd
B%prqs B! B~ n@0 m@4|prqs,_,n,nm
A=bcde A! A=bd n@4 A=dbc m@- A! B=- A=- B=prst B! A!|bcde,bcden,bcden,dnbc,dnbcprst,nprst
A=bcd A! A=ade A! m@0 n@- A~ B=tqrp n@7 m@4 B!|bcd,ade,made,made,m,mn,nm,nmtqrp
A=acde A! m@2 B=sptrq n@4 m@3 A=abce B=rst B=pqrt n@- B=tsr B! A!|acde,acmde,acmdne,acdmne,acdme,acdmetsr,abcmetsr
A=cad A! B=pqr A=dae A=bde n@- A! B!|cad,cad,bde,bdepqr
A=acd A! A=ae n@2 m@4 B%srqtp B%pqrs m@4 B! A!|acd,acnd,acndm,acndm,acndmpqrs,anmpqrse
B%s B! B%pr B~|s,_
A%ec A! n@- B=pqr m@- A%cab n@1 B! B=prst A! B!|ec,ec,ec,enc,encpqr,cnapqrb,cnaprbst
B=qt/p B! m@8 A?abce A! A=aebc B=rpq/_ A! n@4 A~ B=r/sq B!|qtp,qtpm,qtpm,qtpmaebc,qtpmnaebc,qtpmn,mnrsq
A=ec/_ A! m@- B=_/strp A=e/dba m@- n@- n@- B! A!|ec,ec,ec,ec,ec,ecstrp,estrpdba
B=prst B! B=pqt n@3 A=_/deab A=- B! m@2 A!|prst,prsnt,pnqt,pnmqt,pnmqt
A?bcde A! n@- A=- n@6 m@2 A=eab/_ B=p/qrt B=pqst/_ B! A!|_,_,n,nm,nmpqst,nmpqsteab
B=- B! A=cd m@- A! A=ac B~ m@7 A!|_,_,cd,cd,cdm,acm
A=cd A! B=srp m@- A~ n@- B! n@- B=rqps B=stqpr B!|cd,cd,_,_,srp,srp,stqpr
B=rs B! B=rts B=rpsqt m@6 B! A=daeb A=abcde A!|rs,rsm,rpsmqt,rpsmqtabcde
B=qs B! n@6 A%ac A%baec A!|qs,qsn,qsnbaec
B=qrs B! A=bac A! A~ B=rsp n@- B!|qrs,qrsbac,qrs,qrs,rsp
B=prst B! A=bce A=edba A! B=tprsq B~|prst,prstedba,edba
A=- A! n@7 m@- A=bcd/_ A!|_,n,n,nbcd
B%sq B! A=abe A! A=c A! A=abcd m@3 B~ m@1 A!|sq,sqabe,sqc,sqcm,cm,cm,abcmd
A=b/_ A! A=ab/e B=ps/t m@- A! B!|b,b,abe,abepst
A=ade A! A=abec A=deb A=abcd A!|ade,abcd
A=_/abcd A! A=ac/e A! A=- A!|abcd,ace,_
A%acd A! A%cde B%qrst A! B! B%strp B!|acd,cde,cdeqrst,cdestrp
A=ab/ce A! m@5 A=bc/_ A! n@6 A?dbc n@7 B=st A! B!|abce,abcem,bmc,bmcn,bmcn,mn,mnst
A=_/adec A! m@8 B=pq/rt A=c/d A! B! B=p/qr A=a/c n@7 A! B!|adec,adecm,dmc,dmcpqrt,dmcpqrtn,mpqrtnac,mpqrnac
A%eac A! A%eac A! A~ B=t B!|eac,eac,_,t
A=abd/e A! n@- A~ B=qr m@- B! B=tsp B=prst B!|abde,abde,_,_,qr,prst
B%qrt B! A=abcde B%qrs A=abde m@3 m@0 B! B%pqrst A! B!|qrt,qrtm,mqrt,mqrs,mqrsabde,mpqrabdest
A%abde A! B=pqst A~ B! B=pqrs B=pqrst B! n@3|abde,_,pqst,pqrst,pqrnst
A=abcd A! A~ B=tps n@5 n@- B=q m@0 n@6 B!|abcd,_,n,_,m,mn,mnq
A%acde A! A%bcde A%edcab A~ n@0 B%pqst B! m@2|acde,_,n,npqst,npmqst
B%qst B! A=acbde n@0 A! A=cbde A~ B%pqrt B%qst B!|qst,nqst,nqstacbde,nqst,nqst
A%abce A! B=prts B! m@- A%bdea B=sr A! B!|abce,abceprts,abceprts,bdeaprts,bdeasr
B?s B! B=pqs/_ A=acbd B! m@3 A! A=ce B=pqrs/_ B! A!|_,pqs,pqsm,pqsmacbd,pqrsmacbd,pqrsmce
B=pqrst B! n@4 n@2 B=sq n@0 s> m@- B!|pqrst,pqrsnt,pqnrst,npqrst,npqrt,npqrt,nq
B?qrt B! m@2 A=abce/d m@6 B=q B! A!|_,m,m,mq,mqabced
A?bd A! A~ n@-|_,_,_
A=bacd A! A=deba A! A=adc A! n@6 A=aebd A!|bacd,deba,adc,adcn,aebdn
B?qts B! B~ n@3 A=abce A!|_,_,n,nabce
B=pqrt B! B~ A%bcd A!|pqrt,_,bcd
A=acd A! m@3 n@- A=acde A! A=bce A! A=becd m@3 A!|acd,acdm,acdm,acdme,bcme,bcem,bemcd
B%pt B! n@- A=eab B%st B! A!|pt,pt,st,steab
A%ab A! B=qrst A%bcd A%deb m@8 A! B!|ab,abm,demb,dembqrst
B=qrs B! B?st A=ace A! A=abcd A! n@8 B=p B!|qrs,qrsace,qrsabcd,qrsabcdn,abcdnp
A=ebdca A! A=dbac B%rst A~ B!|ebdca,_,rst
B?sr B! m@- m@5 B=_/pq n@3 B! A=cdea A! A=c B=pq/s B! A!|_,_,m,mn,mnpq,mnpqcdea,mncdeapqs,mncpqs
A=eba A! A~ B=qprst B! B=rtps B=tsqr B=t B!|eba,_,qprst,t
B?tqpsr B! B=qrp A=abde A! B! A~ B=pqr B! B?prqt B~|_,abde,abdeqrp,qrp,pqr,_
B%prt B! B%rst A=abce/_ B! A=bc/_ n@8 A=eac/_ B%qprs B~ A!|prt,rst,rstn,n,neac
A=_/bac A! B%tsr A=_/bcde A! A?adce m@- A! B!|bac,bcde,bcde,_,tsr
A=acde A! B=- A=de B! A~ m@8|acde,acde,_,m
B=pq B! A=abc/de m@6 B=prs m@- B! B~ n@- A!|pq,pqm,pq,prs,_,_,abcde
B=tprqs B! m@6 B=pqrt A=ad n@- B! m@7 m@1 A!|tprqs,tprqsm,tprqsm,pqmrt,pqrtm,pmqrt,pmqrtad
B=prs B! B=pt A=acbe A! A=abce A! B!|prs,prsacbe,prsabce,pabcet
B=p/rqt B! m@5 B=_/qrst m@2 n@- B!|prqt,prqtm,prmqt,prmqt,mqrst
B=qspt B! B=prst m@2 A=c/e n@5 A! B!|qspt,qsmpt,qsmptn,qsmptnce,mprstnce
B%pqrt B! B%prst B! n@5 B%pqs B~|pqrt,prst,prstn,n
A=ace A! A=cd n@8 a@5 A!|ace,acen,cena,cnd
A=a/be A! A~ n@0|abe,_,n
B=rq B! B=qr A=ad/e A! B! B=- B!|rq,rqade,qader,ade
B=tspr B! B~ m@8 A?bce n@- A!|tspr,_,m,m,m
A=ace A! A=eba B=qt n@2 n@6 A! B!|ace,acne,acen,enba,enbaqt
A%abe A! A%bde n@5 B%sqrt n@6 m@5 B! A!|abe,aben,aben,abenm,abenmsqrt,bdenmsqrt
B=rpqst B! B=rpt B!|rpqst,rpt
A=adb A! A~ B=psqr n@- B=prsq B=qrst n@- B!|adb,_,_,_,qrst
B=pqst B! n@- n@- n@- A?abe B~ n@5 m@1 n@2 A!|pqst,pqst,pqst,pqst,_,n,nm,mn,mn
A%ac A! m@1 n@-|ac,amc,amc
A=- A! B=qp B! B=prqs A=b B! A!|_,qp,prqs,prqsb
A%acb A! n@2 A%bde b> m@5 A!|acb,acnb,acn,acnm,bdnm
B=pqst B! n@2 A=ad/e B=st B=pt B=qtspr B=qt A! n@8 n@8 B!|pqst,pqnst,pqnstade,pqstaden,pqstaden,qtaden
A=a/bcde A! A=cab/_ A! A=a/bd n@1 A! B%qrs n@2 n@- A=_/abce A! B!|abcde,cab,cnab,nabd,abnd,abd,abce,abceqrs
A=a/bcde A! A=bcd/_ m@6 B=_/ps m@- A! B!|abcde,abcdem,abcde,bcd,bcdps
B=_/rt B! m@6 A=abcde m@- A! A=edba A!|rt,rtm,rt,rtabcde,rtedba
B%rtqp B! B%qrst m@8 B! m@3 B?q B~ m@6 A=ac/de m@3 A!|rtqp,rtqpm,qrstm,qrsmt,m,m,m,macde
A=e A! A=acd m@8 B=ptr n@8 n@2 A! B!|e,em,emn,emn,mnacd,mnacdptr
A%abc A! n@5 n@- B=sr n@7 A%bad m@2 a> A! B! m@4 m@0|abc,abcn,abc,abcn,abmcn,bmcn,amdn,amdnsr,adnsmr,madnsr
A?cbade A! n@1 m@2 A=- A! A=ceab A?baec A!|_,n,nm,nm,nm
A=bde A! n@3 A=abd A! m@- A=acde A?dbe A! A=bd A!|bde,bden,abdn,abdn,n,nbd
A=_/bedc A! B=rst A=a/cebd n@3 m@8 n@0 A=- A=a/bde A! A=_/acbd B! A!|bedc,bednc,bedncm,nbedcm,nbdmae,nbdmaerst,nacbdmrst
B=pqs B! A=abec m@3 B=rps n@7 m@1 B! A!|pqs,pqsm,pqsmn,pmqsn,rpmsn,rpmsnabec
B=pr B! A?eb A! A=cad n@2 m@- B=pst A=a B! A!|pr,pr,prn,prn,pnst,pnsta
A?abe A! n@0 A=abde B%pqrst B! B~ A!|_,n,npqrst,n,nabde
A%bace A! A%adc A! n@- A%eb A~|bace,adc,adc,_
A=ab/edc A! m@3 A~ B=pt/rs B?trq m@- B!|abedc,abemdc,m,_,_
A=- A! A=dc B%qr n@2 B! A!|_,n,nqr,nqrdc
A=bdea A! n@0 B=prs/t n@5 B!|bdea,nbdea,bdean,bdeanprst
B%qts B! A=abde A! B%pst A~ B! m@8 B%tprs m@3 B!|qts,qtsabde,qts,pst,pstm,pstm,tprms
A%abcde A! B=pqst A%aedc m@7 n@- A! B!|abcde,abcdem,abcdem,aedcm,aedcmpqst
B=qrt B! B=sqrtp q@7 A%bedc n@4 A%ba n@- B~ A!|qrt,rtq,rtqn,rtq,_,ba
A?bae A! n@6 A%dceab A%bae A!|_,n,nbae
B%pq B! A%beca B%rt m@5 A! A%cad B! A!|pq,pqm,pqmbeca,rtmbeca,rtmcad
B=qr B! m@4 B=rtq A?b n@8 B=pqts m@6 A! B!|qr,qrm,qrmn,qrnm,qrnm,pqnmts
B=tpqr B! A=ea m@- B=s A! B! B=sqtr B! n@2 B=pqs B=- B!|tpqr,tpqr,tpqrea,eas,easqtr,eansqtr,ean
A=ea A! A=abce A~ n@3 n@7 m@1|ea,_,n,n,nm
A%abe A! B%pst A?ebc A! A%cde B! n@5 A!|abe,_,pst,pstn,pstncde
A=edab A! n@- A~ B%p B%pqrs B%s m@- B!|edab,edab,_,_,s
A%cadbe A! m@2 m@3 m@4 A%dbac A! A%abcd n@- A!|cadbe,camdbe,cadmbe,cadbme,dbacm,dbacm,abcdm
A=a/bc A! B=prst B! B=str A~ B! B=pt n@7 B!|abc,abcprst,prst,str,strn,ptn
A=a/_ A! A~ B=qrt B=prs n@5 B=sptq B!|a,_,n,nsptq
A%d A! A%adb n@7 A~ B=qr B!|d,dn,n,nqr
A=abcde A! A=ea B%rp m@7 m@5 B! A!|abcde,abcdem,abcdem,abcdemrp,emrpa
A=- A! A=dbe A! B=qst A=acebd A! B!|_,dbe,acebd,acebdqst
B=_/ptr B! B=p/rqs B=r/pt A?bcde n@- A! B! m@4 m@3 m@8 m@- A=eda A!|ptr,ptr,ptr,ptr,ptrm,ptrm,ptrm,ptr,ptreda
B%qt B! B%spqtr B~ n@1 A?abcde A!|qt,_,n,n
B%qrst B! B%pt A%cd n@4 m@1 A! B%pqs B~ m@5 n@-|qrst,qrstn,qmrstn,qmrstncd,mncd,ncdm,cdm
B=qrst B! A%dbac n@- A%abc A!|qrst,qrst,qrstabc
B=qs/_ B! m@7 B=_/qr B! B=_/srtpq A=ae A=bda B! A!|qs,qsm,mqr,msrtpq,msrtpqbda
A=_/bc A! n@1 A=deca/b A!|bc,bnc,bndeca
B=- B! B~ n@- A%abde A!|_,_,_,abde
B=p/qt B! m@4 n@4 B=trsp/q B! m@5 A%dca n@0 A!|pqt,pqtm,pqtmn,trspqmn,trspqmn,ntrspqm,ntrspqmdca
B=pqrst B! B=prs m@- B! B=qstpr m@5 B!|pqrst,pqrst,prs,prsm,qsmtpr
A=ad A! A~ B=qstr B=rs B!|ad,_,rs
B=pqst B! m@8 B=pq B=tq B! B=pqrst n@3 A=ac m@4 m@- B! A!|pqst,pqstm,tmq,tmqn,tqnm,tqn,pqnrst,pqnrstac
B%qrst B! B~ A=- A!|qrst,_,_
A=- A! B=spt n@7 A?eba B=qtrp A~ n@8 B! n@7|_,n,n,n,nqtrp,qtrpn
A=dec A! B=qts n@0 A?acbd n@3 B! A! m@7|dec,ndec,decn,decnqts,nqts,nqtsm
B%pqr B! B~ A=ad n@5 A!|pqr,_,n,nad
B?prst B! B=prs/_ B! A=bea m@- A! A=eacd B~ A=be A=ac A~|_,prs,prs,prsbea,bea,_
A%caedb A! A%abce n@8 n@0 B%pqr B! A!|caedb,caedbn,ncaedb,ncaedbpqr,nabcepqr
B%st B! A=dae/c B%qpst B~ A!|st,_,daec
A=abcd A! A=caed n@3 A! n@- A=ceda A! A=abcde A=bcde A! m@1|abcd,abcnd,cnaed,caed,ceda,bcde,bmcde
B=pqr B! B=rs B! n@4 B=qrst B=- B!|pqr,rs,rsn,n
B=pqr/st B! B=- A=bcde m@5 n@0 B~ A!|pqrst,pqrstm,npqrstm,nm,nmbcde
A=bcde A! B=pqr A?abcde A! n@4 B! A=ead A=abd n@- B=qrs B! A!|bcde,_,n,npqr,pqr,qrs,qrsabd
B=pqrst B! A%acd A! B=spqr A~ m@3 n@1 B!|pqrst,pqrstacd,pqrst,pqrmst,pnqrmst,nmspqr
A=ce/b A! B=p/qt B! A=_/cda A!|ceb,cebpqt,pqtcda
B%pts B! n@8 B%rsp n@- A=bacde m@- B! A!|pts,ptsn,pts,pts,rsp,rspbacde
A%ba A! A%abc m@- A! m@7 B=qs n@0 A%dcbea n@- m@- n@4 B! A!|ba,ba,abc,abcm,nabcm,abcm,abc,abcn,abcnqs,dcbnqsea
A%abcde A! n@5 A%cd e@3 A?ecbda A! A%ad B=prst n@1 B! A!|abcde,abcden,abcedn,n,n,nprst,nprstad
B=pst/_ B! B~ m@4 A=b m@- A!|pst,_,m,_,b
B%rqs B! B%pqrst n@3 B! B%tqrps A=c/b B%srtpq A! B! B%pqs B!|rqs,rqsn,pqrnst,pqrnstcb,srtnpqcb,pqsncb
B=qt B! m@0 B=qrps B! n@3|qt,mqt,mqrps,mqrnps
B%pq B! m@3 B%pqrs B! n@3|pq,pqm,pqmrs,pqmnrs
B%qtsrp B! n@4 B%qrst B%tqp n@1 s> m@3 m@6 A?ade A! B!|qtsrp,qtsrnp,qntsrp,qntrp,qntmrp,qntrpm,qntrpm,tnqm
A=deb A! B=p/tsrq A=eba A=bcd A=bcde A=abde A! B!|deb,abde,abdeptsrq
A=ac/_ A! B=pq/rst B! m@7 A=_/abe A?ba m@3 A!|ac,acpqrst,acpqrstm,acpmqrst,pmqrst
B=pt B! B?pt B?rts A%abde m@7 A%bcde A%cd n@1 A! n@- B!|pt,ptm,pntm,pntmcd,ptmcd,mcd
B=- B! A=ac A! A=abe B=_/sr B! A~ n@-|_,ac,acsr,sr,sr
B=- B! B=trpq A=aed B! A! A=eba B=s B~ A! m@1|_,trpq,trpqaed,aed,eba,emba
A%abcd A! B%tsr m@4 B! A%abce A! A~ B%tqprs B!|abcd,abcdm,abcdmtsr,abcemtsr,mtsr,mtqprs
B=stpr B! B=st B! m@- m@5 A%abde B=sqtr m@2 B! A!|stpr,st,st,stm,stm,sqtmr,sqtmrabde
B=tqrp B! A=d/b A=adb/c B=pqr B=tpr n@3 A! m@4 B!|tqrp,tqrnp,tqrnpadbc,tqrnmpadbc,tnmpadbcr
A=d/b A! B%tsrqp B!|db,dbtsrqp
B%pqrs B! B%qst A%bde m@3 B%pqrs A%abc B! A!|pqrs,pqrms,pqrms,pqrmsabc
B=qt B! n@- m@- n@0 n@5 B=rpst A=abcde A! B!|qt,qt,qt,nqt,qtn,qtnabcde,rpstnabcde
B=- B! m@0 B=p B! A=ac B=qsr B! A!|_,m,mp,mqsr,mqsrac
A%beca A! m@- B%pqrst B! n@- m@4 B%ts B!|beca,beca,becapqrst,becapqrst,becampqrst,becamts
B%rst B! m@1 A%cabd B%rpq B~ A%ceb m@7 A!|rst,rmst,m,m,mceb
A=- A! n@0 m@1 A=abd n@- m@5 m@0 A=bad A!|_,n,nm,m,m,m,mbad
A=bcad A! B=qst A=abce B=trp B! A=abcde A!|bcad,bcadtrp,abcdtrpe
B=qsrt B! n@0 m@- B=ptrsq B! m@- n@1|qsrt,nqsrt,nqsrt,nptrsq,nptrsq,pntrsq
B=pr/t B! B~ n@2 n@8 m@3 A=cb A!|prt,_,n,n,nm,nmcb
A=abcde A! B=pqt B! B~ A=abce A!|abcde,abcdepqt,abcde,abce
B=pqs/t B! B~ A=bed A! A=edb n@1 A!|pqst,_,bed,bned,nedb
A=bdce A! A=cdab n@- m@3 B%prst e@0 B! A!|bdce,bdce,bdcme,ebdcm,ebdcmprst,cmprstdab
B=pqrst B! A=cab/e n@8 n@- B=qrst A! B!|pqrst,pqrstn,pqrst,pqrstcabe,qrstcabe
B=pqrt B! B~ n@1 n@8 A%abcde A!|pqrt,_,n,n,nabcde
B=_/ps B! n@- A=bc/a B=t/pr B=r/st n@7 B! A!|ps,ps,psn,snrt,snrtbca
B=pqs B! A=_/ab n@- B=tr A?acd A! n@- B~ m@2|pqs,pqs,pqs,pqs,_,m
B=- B! A=ca B=spt B! A! A=- B=qr A! A=cba B! A!|_,spt,sptca,spt,qr,qrcba
B=prst B! B=pqt A=ab/_ B~ A=a/bd A!|prst,_,abd
A%ecd A! m@2 B%qrs n@7 m@6 A~ n@- B! B~|ecd,ecmd,ecmdn,ecdnm,nm,m,mqrs,m
B=rtqsp B! B=st A=cd B=prst B! B?r B~ A! A=ba A!|rtqsp,prst,_,cd,ba
A=_/a A! B=qrtps A~ B! n@7|a,_,qrtps,qrtpsn
B=pqr B! A%acd m@8 B=sp m@1 n@5 m@- A! B=pqst A%abcde A! B!|pqr,pqrm,pmqr,pmqrn,pqrn,pqrnacd,pqrnabcde,pqnabcdest
B=pqrs/_ B! n@- A=aecd A!|pqrs,pqrs,pqrsaecd
B=q B! A=abcde A! B~ n@0 A=dbca A!|q,qabcde,abcde,nabcde,ndbca
A=ce A! B%prst m@3 A=bcd B%q B! A!|ce,cem,cemq,bcmqd
A%bcde A! B=- A%ac m@1 B! n@2 c@5 A! B=sq/pt A~ n@5 B!|bcde,bmcde,bmcde,bmncde,bmndec,amnc,mn,mn,mnsqpt
A=bac A! B%rqts B! n@8 A=- m@- B%sp A~ B!|bac,bacrqts,bacrqtsn,bacrqtsn,rqtsn,spn
B=qtrp/_ B! A%be n@8 A! m@5 B=ps/tq B!|qtrp,qtrpn,qtrpnbe,qtrpnmbe,pnmbestq
B=prst B! m@0 m@8 n@8 B=pr m@8 B!|prst,mprst,prstm,prstmn,prstnm,prnm
B=prt B! B=sqrtp A=ade B=rst B! A!|prt,rst,rstade
B?rtpq B! n@6 B=_/tpsq B! B=_/stqrp B!|_,n,ntpsq,nstqrp
A=abd A! A=abce A~ B=pt/rq B!|abd,_,ptrq
A=bde A! A=ab A! A=de A=cae A!|bde,ab,cae
A=abcde A! n@- n@2 m@1 n@0 B=st B!|abcde,abcde,abncde,ambncde,nambcde,nambcdest
B%pqr B! A%_ m@5 B?pq B%rs A! A~ B%pqrst B!|pqr,pqrm,pqrm,pqrm,pqrmst
A=ea A! n@- A=bcde A! A=dba A!|ea,ea,bcde,dba
A%d A! n@- A%abc A!|d,d,abc
A=b/e A! B%pqst B! n@5 A~|be,bepqst,bepqsnt,pqsnt
B%prt B! m@1 B%pqs n@4 m@7 B!|prt,pmrt,pmrtn,prtnm,pqsnm
A=acd A! B=pqst A=- m@6 m@- B! n@3 B~ n@8 A!|acd,acdm,acd,acdpqst,acdnpqst,acdn,acdn,n
B=rst B! A=bcde/_ A=a/bce m@- B~ m@1 m@0 A!|rst,rst,_,m,m,mabce
A=acde A! B%qpt m@2 A=abce m@- B! A=- A!|acde,acmde,acde,acdeqpt,qpt
B=qstr B! n@- n@0 m@1 B=stq B=tqrs A%ebad m@0 B! A!|qstr,qstr,nqstr,nmqstr,mnqstr,mntqrs,mntqrsebad
A%cda A! A%de m@- n@- B%rs B! n@4 m@1 B%qst n@0 n@8 A! B!|cda,cda,cda,cdars,cdarns,cmdarns,ncmdars,cmdarsn,dmersn,dmeqsnt
B=qrs B! n@- A=edc B=sqrp A! m@2 m@- B!|qrs,qrs,qrsedc,qrmsedc,qrsedc,sedcqrp
A=abcd A! n@- n@6 A=eadcb A! B=pr/_ B!|abcd,abcd,abcdn,eadncb,eadncbpr
B=prs/_ B! m@1 B=q/ptr A?ae n@- B! B=p/rs B! A!|prs,pmrs,pmrs,mqptr,mrps,mrps
A=cde A! B%t A~ m@0 m@7 B%pst B%ptqsr B!|cde,_,m,m,mptqsr
B=ptrq B! A=ab B=pqtrs B! m@- A! A=ebc A!|ptrq,pqtrs,pqtrs,pqtrsab,pqtrsebc
A=ab/cde A! m@3 n@- B=qsrp A=a/c A~ B!|abcde,abcmde,abcmde,m,mqsrp
A=bcde A! m@- m@- A=be A=cde A! m@3 A?be B=rq B! A!|bcde,bcde,bcde,cde,cdem,cdemrq,mrq
A=deb A! m@0 A=c n@3 B=- A! B!|deb,mdeb,mdenb,mnc,mnc
A?cde A! A%abe m@0 B%prs B! A! A%ac A~ m@5|_,m,mprs,mprsabe,mprs,prsm
B%qs B! n@- A=abe n@2 B%rsqp A! B!|qs,qs,qsn,qsnabe,rsnabeqp
B=pqrt B! A=aed B=rtsq p@7 A=aeb A! B! n@- B=- B!|pqrt,qrtp,qrtpaeb,rtaebsq,rtaebsq,aeb
B%pqrt B! A%acde A%deca n@0 m@4 m@- m@- A!|pqrt,npqrt,npqrmt,npqrt,npqrt,npqrtdeca
A=bc/de A! n@- m@6 A=_/dcb B=qrs A! B!|bcde,bcde,bcdem,dmcb,dmcbqrs
B=- B! B~ m@4 m@-|_,_,m,_
B?qtp B! B=p/t n@8 n@- B! n@8 A=abcde B=pq/r A! B=pqrs/_ A=ecd A! B!|_,n,_,pt,ptn,ptnabcde,ptnecd,pnecdqrs
A?acde A! m@8 m@5 A?bcde m@5 m@4 B=prst/_ m@6 B! A!|_,m,m,m,m,m,mprst,mprst
A=a/be A! B?qtpr A=- n@1 B! B=st m@3 m@2 B! A! m@- A=_/cdbe A!|abe,anbe,anbe,anbme,anmbe,anmbest,nmst,nst,nstcdbe
A=- A! m@2 m@1 B=prst A=_/ace B! A!|_,m,m,mprst,mprstace
A%abc A! A%aeb A! m@3 n@5 A%dbe A! A~ n@-|abc,aeb,aebm,aebmn,dbemn,mn,m
A?edacb A! B=pqs n@0 A%bcde m@1 B! A! m@-|_,n,nm,nmpqs,nmpqsbcde,npqsbcde
B=p/qst B! B=r/tp A=abce m@7 A! n@0 A=cae n@6 B! A!|pqst,pqstm,pqstmabce,npqstmabce,pqstmanbce,tmanbcerp,tmncaerp
A?dbac A! B%sprt A%bce A~ B%rqtsp B! B%pqrt r@4 B! n@-|_,_,rqtsp,qtspr,qrtp,qrtp
B%tr B! n@6 A?c m@- n@6 B%pqrst A! B~|tr,trn,trn,trn,trn,n
A=cb/_ A! A=de/_ B%tspq m@7 A! B! B~|cb,cbm,mde,mdetspq,mde
A=cdbe/_ A! n@3 B=prs B! A=ace/_ B=pqr A! B!|cdbe,cdbne,cdbneprs,acneprs,acnepqr
B=p/qr B! n@- B=- r@3 B! B=- A%bc B~ A!|pqr,pqr,pqr,_,_,bc
B=prst B! A=_/bdae m@- B=pqst n@5 A! m@- A~ s@7 B!|prst,prst,prstn,prstnbdae,prstnbdae,prstn,prtns,ptnqs
A=_/dae A! A=a/c A! m@4 A?abe A=ae/_ A!|dae,ac,acm,ame
B=tsp B! B?pqst A=ac B! A! B~ A=decb A~|tsp,_,ac,ac,_
A=abcde A! A=abcde A! m@0 m@7|abcde,abcde,mabcde,abcdem
A=abde/_ A! B=- B! B~ m@4 m@5 A=ad/cb m@3 A=a/bc A=_/abc m@2 A!|abde,abde,abde,abdem,abdem,abdme,abmde,mabc
B=pt/q B! B=_/strq B! m@5 m@1|ptq,strq,strqm,smtrq
A=ace/_ A! m@7 B=pr/st B! B=p/rt B!|ace,acem,acemprst,acemprt
B%tqps B! A=cde B%qrst q@8 m@2 B%qr B! A!|tqps,tpsq,tpmsq,qmr,qmrcde
B=pqrst B! m@8 A=ab B=st m@- B=qrt q@2 B! B~ A!|pqrst,pqrstm,pqrst,prqst,rqt,_,ab
B=sqtr B! B?pqrst m@4 A=dca/_ B! n@8 A! B=rs B!|sqtr,sqtrm,m,mn,mndca,mndcars
A%cad A! B=- n@- B! A%ae d> B=sp/_ B! A%bce c> A!|cad,cad,cad,ca,casp,asp,csp
A=abcde A! B%pqrst m@7 A=abde B! A! A=abde n@5 A!|abcde,abcdem,abcdempqrst,abdempqrst,abdemnpqrst,abdemnpqrst
B%strp B! m@6 B%pst A=ceab/_ A! B!|strp,strpm,strpmceab,pstmceab
B%pqrt B! n@2 n@6 m@5|pqrt,pqnrt,pqrtn,pqrtnm
A=abde/_ A! B=pqrt A=daec/_ m@5 A=_/bce B! n@5 B?r A~ B!|abde,abdem,abdempqrt,abdemnpqrt,mnpqrt,mn
A=bde A! n@3 A?bac A~ B=_/pqs n@- B!|bde,bden,n,_,pqs
A=adc A! n@3 A=aebc n@2 A!|adc,adcn,adnc,anebc
B%p B! B%tsp m@1 B! B%pqrs m@- n@1 A?abcde B! m@8 m@8 A!|p,pm,tmsp,tsp,tnsp,pnqrs,pnqrsm,pnqrsm,pnqrsm
A=deab A! A=abde A=abcde m@6 A=abce B=- A=acde B! A!|deab,deabm,deabm,amcde
A=a/e A! B%qrps A~ n@4 B%pt B%rs B%sqr B!|ae,_,n,nsqr
B=sqr B! A=abd/e m@7 n@7 n@- A! B~|sqr,sqrm,sqrmn,sqrm,sqrmabde,mabde
A%abcd A! m@0 A~ B%rspt B!|abcd,mabcd,m,mrspt
A%ecb A! m@0 A%ade A!|ecb,mecb,made
B%pr B! B%sr m@7 m@- p@7 n@- m@6 B! n@0|pr,prm,pr,rp,rp,rpm,rsm,nrsm
A=adebc A! n@3 B=qt/p B! n@1 B?tpq B=p/s B!|adebc,adenbc,adenbcqtp,andebcqtp,andebcps
B=sqptr/_ B! m@- m@- A=c/d A! m@7 B~|sqptr,sqptr,sqptr,sqptrcd,sqptrcdm,cdm
B?pqs B! B=rst B! B=prst B! B=pqrst A=abce A! B!|_,rst,prst,prstabce,pqrstabce
A%abd A! B=qpt/rs A~ B! n@7|abd,_,qptrs,qptrsn
A=aed A! A?cdb A=bde n@8 A!|aed,aedn,bdne
A=ad/e A! n@3 A=ebc/_ A~ m@8 m@8|ade,aden,n,nm,nm
A=_/ce A! B=tp/_ A=a/dbe A~ B! B=_/rqsp n@2 B!|ce,_,tp,tpn,nrqsp
A=bedca A! n@6 B=s m@- B=qrt m@0 B=rts n@1 B!|bedca,bedcan,bedcan,mbedcan,mnbedca,mnbedcarts
B=- B! A=eabc/_ B=qst A=ac/e m@- A! B=sq A=a/cd B! A!|_,_,ace,acesq,asqcd
B%rtqp B! A=bedca A! B%qprts n@8 A=ac A! B!|rtqp,rtqpbedca,rtqpbedcna,rtqpnac,qprtnacs
B%prt B! B%rqsp A=_/acde A! A=dbce/a B! A=a/d d@5 A~|prt,prtacde,rqsacdep,rqsacdep,rqsp
B%spqr B! n@4 n@0 B%rs m@0 A=bda B%qrt A! B!|spqr,spqrn,nspqr,mnspqr,mnspqrbda,mnqrtbda
B=rs B! B=rst B~|rs,_
B%rqs B! A=abcd m@1 n@7 B%tqpr A! B! A?acde A!|rqs,rmqs,rmqsn,rmqsnabcd,tmqpnabcdr,tmqpnr
B%pqrs B! A%ae m@8 m@4 B%sqrt A! A%daeb A%abcd B! A!|pqrs,pqrsm,pqrsm,pqrsmae,sqrtmae,sqrtmabcd
A=a A! B=pq/rst A=dcab A! A=abde A! B!|a,dcab,abde,abdepqrst
A%ea A! n@- n@3 B=qst m@7 B!|ea,ea,ean,eanm,eanmqst
B=s B! A%ebdc B~ A!|s,_,ebdc
A=adecb/_ A! A=a/bce B=sprq B=pqrs A=c/_ A! A?ce B=prst A! B!|adecb,c,_,prst
B%sp B! m@4 A=acde n@5 B%qrs n@6 s@4 B%pqrst A! n@- B%pqrst B!|sp,spm,spmn,spmn,pmns,pmnsacde,pmsacde,qmpacderst
B=qrpt B! B=pst B=qt A=ce m@6 B! A!|qrpt,qrptm,qtm,qtmce
A=da A! m@- A=cd m@2 A~|da,da,dam,m
A%ab A! B?trs A%caeb B! A! A%abcde c@7 A~ B~|ab,ab,caeb,aebc,_,_
B=qr/_ B! B=rpqt/_ n@3 m@6 B! B~ A=e n@8 m@3 A=cbae A!|qr,qrn,qrnm,rnmpqt,nm,mn,nm,nmcbae
A=abce A! A=- m@6 B=tsrq A~ n@5 B! m@3 B=pqrst n@3 B=prt B!|abce,abcem,m,mn,mntsrq,ntsmrq,tsmnrq,mnprt
B%ptqsr B! A=abcd B%qst B~ m@0 A=acd n@6 A! n@- n@-|ptqsr,_,m,mn,mnacd,macd,macd
B%qs B! A=ade B~ A! A~|qs,_,ade,_
B=prst B! B=qsp n@6 B! B~ A%abce A! A%abcde A!|prst,prstn,qsnp,n,nabce,nabcde
A=- A! n@8 B=pr/_ A=abcde A! B!|_,n,nabcde,nabcdepr
B=rst B! B=qtsrp B~ A=_/ace m@8 A=bcd/_ A!|rst,_,m,mbcd
B=prt B! A%ae B=tsrq B! B=stqr B=pqrt B! A!|prt,tsrq,pqrt,pqrtae
B%ps B! B%pq B~ A%abde m@0 A%ace A%cde m@- n@1 A!|ps,_,m,_,n,ncde
A%bc A! m@5 A%eba A%abde B=tsrq A! A~ m@- B!|bc,bcm,abmde,m,_,tsrq
B=prqs B! A%cde B=rst A%bcde n@3 A! B!|prqs,prqns,prqnsbcde,rnsbcdet
A%abe A! B=prqts n@1 A%cde A%abcde n@7 B! B=pq A! B~ A%ced A!|abe,anbe,aben,abenprqts,abcnprqtsde,abcnde,cedn
B=pt B! A%edbca B=rs B=st A! m@0 B! B=- B! B=qtsp B! n@-|pt,ptedbca,mptedbca,mstedbca,medbca,medbcaqtsp,medbcaqtsp
B%stq B! A=_/ce m@- m@- A! A=abd/e A! A~|stq,stq,stq,stqce,stqeabd,stq
B%rt B! n@- m@- A=ed/_ m@2 B%pqrs A! A~ B! n@-|rt,rt,rt,rtm,rtmed,rtm,pqmrs,pqmrs
A=cae A! A=ecba A! A=abd A=aecd n@3 A=cae A! A=abce A!|cae,ecba,ecbna,cnae,nabce
A?ade A! m@7 B%pqrst B! A=ac/_ A!|_,m,mpqrst,mpqrstac
A%bca A! B?rpqs B! B=qtp/_ A~ B!|bca,bca,_,qtp
A%ace A! B=qr A%eabcd B! B=pqr n@4 e@4 B~ n@1 m@1 n@3 A!|ace,aceqr,aceqnr,acqner,acne,ance,amnce,amcne,emanbcd
B=r B! B=rs A%abcde B=- n@- A! B!|r,r,rabcde,abcde
B%pq B! A=dc B~ n@2 n@0 A!|pq,_,n,n,ndc
B?pqrt B! A%aeb A! A%bd n@- B=psqr n@- A! B!|_,aeb,aeb,aeb,bd,bdpsqr
B%t B! n@6 B%pqrst B! B%pqs B!|t,tn,pnqrst,pnqs
A%edcba A! B=pqrst A?ead A%abde e> A! B! B=- n@3 A%ad B! A!|edcba,dcba,bde,bdepqrst,bdenpqrst,bden,dn
A%acbe A! A~ m@- m@0 m@7 B%prst n@- B!|acbe,_,_,m,m,m,mprst
B=q/t B! A%acd n@4 B~ A!|qt,qtn,n,nacd
B%qrt B! A=_/beda n@1 B%tsp n@- B! m@- A=- B%pqst B~ A!|qrt,qnrt,qrt,tsp,tsp,_,_
A=cae A! n@- B%pqs m@3 n@- B! n@0 n@1|cae,cae,caem,caem,caempqs,ncaempqs,cnaempqs
A=dbaec A! n@2 A=abcde e> m@0 A! A?beca m@7 A!|dbaec,dbnaec,dbnac,mdbnac,mnabcde,nabcdem,nm
A=ae A! B=pqr n@3 A=abcd A=- A! B! B=qspr n@2 m@2 B!|ae,aen,n,npqr,pqnr,pqmnr,qmnspr
B=pqrst B! B=pq B=pqt B! A=cdaeb n@4 m@- A=edc m@- n@- A! B=qst B!|pqrst,pqt,pqtn,pqtn,pqtn,pqt,pqtedc,qstedc
B=prs/t B! B~ A%ade m@4 n@0 A! m@5 m@4 m@6|prst,_,m,nm,nmade,nadem,nadem,nadem
B=pqrs/_ B! B=- A%bca B~ n@0 A!|pqrs,_,n,nbca
A=b/_ A! B%spqt A=bc/de m@3 A! B!|b,bm,bmcde,bmcdespqt
B=- B! B=qs B! m@2|_,qs,qsm
A%ade A! n@0 B?tqsrp n@1 m@6 n@- A%acb m@- A! B!|ade,nade,ande,andem,adem,ade,acb,acb
B%pqst B! n@- A=caeb/_ A! B?ptqs m@- A=cd/ea A! B!|pqst,pqst,pqstcaeb,pqstcaeb,pqstcdea,cdea
A%abde A! A%abcde A! B=pqr/st A%acde A! A%de B! A!|abde,abcde,acde,acdepqrst,depqrst
A=abcde A! B=qrtp B=pqt A=cabe B! A!|abcde,abcdepqt,cabepqt
B=p/qrst B! A?abd B=_/qrst A=abce m@0 B=r/q B~ A!|pqrst,mpqrst,m,mabce
A=abcde A! A=bd b> c@6 a@4 B=ts/rq B! A!|abcde,acde,adec,deca,decatsrq,dtsrq
A%daec A! A%bce A! A%cbe A~|daec,bce,_
A=cade A! B=pqrs/_ m@3 B! m@- B~ m@8 A=ec A! m@1|cade,cadme,cadmepqrs,cadepqrs,cade,cadem,emc,emc
A=ed A! A~ n@0 m@5 m@- B=pqrst n@5 B!|ed,_,n,nm,n,n,npqrst
A=dce A! B%rtps n@2 B! A?aeb B%rst B%trp B! B~ A! A~|dce,dcne,dcnertps,dcnetrp,dcne,n,n
B%qs B! n@7 A%abde A! A%cbd A%cbead A!|qs,qsn,qsnabde,qsncbead
A%d A! A?ed B=pqrs A%bad A! m@2 B! m@8 n@1 m@6|d,bad,bamd,bamdpqrs,badpqrsm,bnadpqrsm,bnadpqmrs
A%acdeb A! A%acde B=rtq B! A! B=r B! m@1|acdeb,acdebrtq,acdertq,acder,amcder
A=_/abcde A! n@0 B=t B! B=rst m@6 t@1 n@7 B!|abcde,nabcde,nabcdet,nabcdemt,ntabcdem,tabcdemn,rstabcdemn
B?rst B! m@6 B%r n@6 m@3 A=bcde/_ B! A!|_,m,mn,nm,nmr,nmrbcde
A=a A! B%pqrt n@4 B! B%qrst A=bcde B! A!|a,an,anpqrt,anqrst,nqrstbcde
A=ea/_ A! B=prt B! m@7 A=e/bc B~ A!|ea,eaprt,eaprtm,eam,embc
A=bcd A! n@3 A=c A=c A!|bcd,bcdn,cn
A%bcde A! m@0 n@- A%abcde n@- B%pst A%bc B! A%cde c> A!|bcde,mbcde,mbcde,mbcde,mbcdepst,mbdepst,mcepst
A%bcde A! A?abcd A! A%bcde m@1 A%a A!|bcde,_,m,ma
B%rs B! A=_/abde A! m@8 n@2 m@6 A=_/abce A!|rs,rsabde,rsabdem,rsnabdem,rsnabdme,rsnabmce
B=pt B! n@- B=qrs A%e B=prt n@6 A%eca B! A! B=tqsp B!|pt,pt,ptn,prtn,prtneca,tnecaqsp
B=p B! A=- m@0 A! B=srt A=acd/e m@8 A~ B~ n@4|p,mp,mp,pm,pm,m,mn
A?ac A! m@1 n@5 n@7 A=cba m@0 B=qrp A! B!|_,m,mn,mn,mn,mncba,mncbaqrp
A%abc A! A~ B=qps/tr m@4 B! B=pqr/s B!|abc,_,m,mqpstr,mpqrs
B%spqr B! B%sprqt n@5 p> B! B%pq A=acd/e B! A!|spqr,spqrn,sqrn,srqnt,pn,pnacde
A=ecad A! A=ba B=qrst B! n@- A!|ecad,ecadqrst,ecadqrst,baqrst
A=abcde A! B=pr A=cdea B=qrps A~ B!|abcde,_,qrps
B=psrt B! m@6 n@8 m@0 m@5 A=aeb B=rs n@- m@1 B! A!|psrt,psrtm,psrtmn,mpsrtn,psrtnm,psrtm,pmsrt,mrs,mrsaeb
A%cde A! n@- A%bd n@0 A%cbda m@0 A!|cde,cde,ncde,mncde,mncbda
A=acb A! B=qst B! A?cde B=pqst B~ A!|acb,acbqst,acb,_
A=cbe A! n@6 A~ B=sp B!|cbe,cben,n,nsp
B%prst B! n@8 m@- n@8 A=cba/e A!|prst,prstn,prstn,prstn,prstncbae
B=r/p B! A?eabdc m@- n@- B=_/pqst m@- A! B!|rp,rp,rp,rp,rp,pqst
B=pqr/s B! B=_/pqst n@- B! A=dea/cb n@3 B~ m@4 A!|pqrs,pqrs,pqst,pqsnt,n,nm,nmdeacb
A=ab/cd A! A=b/cd n@8 A=_/ace A! m@1 A=_/bd A!|abcd,abcdn,acne,amcne,mnbd
A%abe A! A%baec B=qs A%bcd m@1 n@4 B=tqs B=psqr A! B!|abe,ambe,amben,bmcdn,bmcdnpsqr
B%tqrps B! A=ac A! B~|tqrps,tqrpsac,ac
A=ade A! m@2 A=bcd n@6 B=pqrt B! B=- B! A!|ade,adme,admen,admenpqrt,admen,bcdmn
B=pqrst B! B=qrt B! B=sqr A=ade A! n@2 m@4 B! B=- B!|pqrst,qrt,qrtade,qrntade,qrntmade,sqrnmade,nmade
A?abe A! B=pqrst m@7 B=qrt A=bae/c n@3 B! A!|_,m,mn,mnqrt,mnqrtbaec
B=rsq B! B=pqrst m@8 B!|rsq,rsqm,pqmrst
B%pqrst B! B~ A=bce n@0 m@3 n@- A!|pqrst,_,n,nm,m,mbce
B=qt/s B! A%ed A%abe m@0 m@2 B=p/qst A! B~|qts,mqts,qtms,qtmsabe,mabe
B=t/q B! A=e B=t/sr B~ A=de A! A=ade n@4 n@0 m@5 A!|tq,_,de,den,nde,ndem,nadem
A?ace A! A~ n@- B=tqrp m@8 n@1 B=rst m@8 B!|_,_,_,m,mn,nm,nmrst
A=abc A! A=c m@8 A! A=abcd A!|abc,abcm,cm,abcmd
A=ec A! m@6|ec,ecm
B=pqrst B! A=ecb B=pqrs A=deb B?qsrpt B=pqrs B! A!|pqrst,pqrs,pqrsdeb
A=bce A! A=ae B=- A! A=- A! B!|bce,ae,_,_
B?rqp B! B=pst B=- B! n@0 A=ad/e A=bcd/e A!|_,_,n,nbcde
B=p/t B! n@- m@8 A=bae A! B=q/_ B!|pt,pt,ptm,ptmbae,mbaeq
B%pqt B! A?cade n@4 A=_/adce B%qps m@7 A! B!|pqt,pqtn,pqtnm,pqtnmadce,qpsnmadce
A=abde A! A=de B=pqrst m@7 B! A~ m@- B=q B=pqrst B=pqrs B!|abde,abdem,abdempqrst,mpqrst,pqrst,pqrs
A=ade A! A=bda B=t/qsp A=dabc B=pr/t B! m@3 A! A~|ade,adeprt,ademprt,dmprtabc,mprt
B?pqrst B! B=sprt A%dcabe B=srt n@2 A! m@- B!|_,n,ndcabe,ndcabe,ndcabesrt
B=rqts B! B~ n@6 A=dcba n@2 n@4 A=dbea m@- A!|rqts,_,n,n,n,n,ndbea
B=pqst B! A=bcde B~ A!|pqst,_,bcde
A?dcabe A! A=adb B?pt m@2 B=pq/rst m@- B! A!|_,m,_,pqrst,pqrstadb
A=ae A! B=qrst A=ade B! A!|ae,aeqrst,adeqrst
B%qrt B! A=- A=bed m@5 B%prs m@8 B! A! A=bd A=acd n@7 A!|qrt,qrtm,qrtm,prsm,prsmbed,prsmbedn,prsmacdn
A=_/ce A! n@1 A=_/dbe A! A~ B=srpt B! B=rqps B! m@5|ce,cne,ndbe,n,nsrpt,nrqps,nrqpsm
B=pqt B! A%bcde A! B=pqst B=rs B! B=ptqs B!|pqt,pqtbcde,bcders,bcdeptqs
B=_/pqrst B! m@- n@6 B=prst/_ m@1 n@6 m@5 m@6 B!|pqrst,pqrst,pqrstn,pmqrstn,pmqrstn,pqrstmn,pqrstnm,nmprst
A=abce A! A=abce A=ace A=ecbd A! A=abd A!|abce,ecbd,abd
B=_/q B! B=spr/_ q@2 m@8 A=eb B! A!|q,q,qm,mspr,mspreb
A=acde A! m@- B%qs n@5 B!|acde,acde,acden,acdenqs
B=st B! A=_/ed B=tqp B=sqpt B! A!|st,sqpt,sqpted
A%dcba A! n@7 B%pqst n@3 B! A%cadb B%ps B! A! B%pqs m@7 B!|dcba,dcban,dcbna,dcbnapqst,dcbnaps,cadnbps,cadnbpsm,cadnbpqms
A%cd A! A%deba A! m@1 B=_/prst B!|cd,deba,dmeba,dmebaprst
B=pqrst B! A=bcd B=prs n@7 A! A=abcde A! A=acd n@8 A~ B!|pqrst,pqrstn,pqrstnbcd,pqrstnabcde,pqrstabcnde,pqrstn,prsn
B=trqp B! m@6 A=cba/_ B=pqrs A=abe/_ B=tr A! B! A=_/abd m@6 A!|trqp,trqpm,trqpmabe,trmabe,trabem,trmabd
A=- A! B%prt B%rtp B! m@7 n@2 m@8 A=edcba B%pt A! B!|_,rtp,rtpm,rtnpm,rtnpm,rtnpmedcba,ptnmedcba
B=rtqs B! B=st r@1 B! B=tsp n@1 n@2 m@2 n@2 n@- n@1 B!|rtqs,trqs,st,snt,stn,stmn,stnm,stm,sntm,ntmsp
A=abce A! m@- A=eba e> B=stp B! A!|abce,abce,abc,abcstp,stpba
B%pqr B! A=c/bda A=abce/_ A=eda/_ B%prst A! B!|pqr,pqreda,prsedat
A=abd/e A! A~ n@1|abde,_,n
A=abdec A! B=s m@6 n@0 A=bce A! B=- n@7 n@- B=rt A?cbade B! A!|abdec,abdecm,nabdecm,nbcme,bcmen,bcme,bcmert,mrt
A=ca/_ A! A=bed/_ m@4 A! m@0 A=a/cbe n@- A! B%rst B!|ca,cam,mbed,mbed,mbed,macbe,macberst
B=s/tqr B! B=p/st B=sqp/_ A=ebdc/a B! m@6 n@2 A!|stqr,sqp,sqpm,sqnpm,sqnpmebdca
B=p/qrs B! n@- B=q/rst B! B=t/p A=bde A! B!|pqrs,pqrs,rsqt,rsqtbde,bdetp
A=abd A! B=_/pr n@8 m@- B!|abd,abdn,abdn,abdnpr
A%ab A! A%bcde n@3 A! m@6 n@- A%eabc A%ebd A%ebdc b@4 B=sp/_ m@2 A! B!|ab,abn,bcnde,bcndem,bcdem,cdemb,cdmeb,bdmce,bdmcesp
B=ps B! A?bea n@- B=qprst B! B=- B! A!|ps,ps,qprst,_,_
B%rptsq B! B%tr A=_/abcde A! A=_/dba A=bd/ca B%psq A! m@- s@5 B!|rptsq,rptsqabcde,rptsqcbda,rptsqcbda,rptqcsbda,psqcbda
B?qst B! A?abc A! B%rtqsp B!|_,_,rtqsp
B=_/_ B! B=pqr/s A=_/bad B! n@5 m@4 A!|_,pqrs,pqrsn,pqrsmn,pqrsmnbad
A%abde A! m@- B%qt B%trs A%cb B! B?rst B! A~|abde,abde,abdetrs,abde,_
A=cd/_ A! m@3 B?qpst m@1 A=e/bc B! m@2 B=rt A! B!|cd,cdm,cmd,cmd,cdm,mebc,mebcrt
B%pqsr B! n@- n@- B~|pqsr,pqsr,pqsr,_
A=bdc A! A?dcbe A~ m@0 B=pqr B=prst m@8 n@1 B=pr B!|bdc,_,m,m,mn,mnpr
A=ea A! m@7 A=bcad n@5 B=ptrsq/_ n@- B! m@0 B=q/rst B=tqr/_ q> A~ B!|ea,eam,eamn,eam,eamptrsq,meaptrsq,meaptrs,mptrs,mtr
A=cbea A! B?st n@4 n@5 A=bde A! A=abcd A~ n@6 B=qrs B!|cbea,cbean,cbean,bden,n,n,nqrs
B%ptrs B! A?cda A=ebadc A! A=abcde A!|ptrs,ptrsebadc,ptrsabcde
A=eacdb A! n@0 A~ m@2 n@-|eacdb,neacdb,n,nm,m
B=rq B! n@2 B=prq A%abc n@- m@7 A! B!|rq,rqn,rq,rqm,rqmabc,prqmabc
B%s B! n@3 B?pqst m@3 B%tpq B%prsq B! B%trp m@6 A=c A=- B! A!|s,sn,snm,pnmrsq,pnrsqm,tnrpm,tnrpm
B%pqr B! A=bdec A! B%stqr B!|pqr,pqrbdec,stqbdecr
A=abcde/_ A! A=a/bd A! A=_/bace m@- m@- B=rtq B! A!|abcde,abd,abd,abd,abdrtq,brtqace
B%prst B! A%acde B%tsq n@5 n@- A! B!|prst,prstn,prst,prstacde,tsqacde
A=adc A! m@1 A=dbe B%qrs B! B%pqrt A! B!|adc,amdc,amdcqrs,mdqrsbe,mdpqrbet
B=rts B! m@1 n@1 n@2 B=qr A=cd A! B! B=tsqr m@- A=bea B! A!|rts,rmts,rnmts,rmnts,rmntscd,qrmncd,qrncd,tsqrncd,tsqrnbea
A=daeb/_ A! B=pqst/_ B=q/s A~ B! m@-|daeb,_,qs,qs
A=e A! A?ebadc A! n@- B=rs/_ B! B=_/strp A=cde A! B!|e,_,_,rs,rscde,cdestrp
B=- B! m@8 B=pqs m@6 A%aecdb B! A! B=tsprq B!|_,m,m,mpqs,mpqsaecdb,mtsaecdbprq
A=beac/_ A! A=_/e A~ n@- n@4 B=qts n@6 B!|beac,_,_,n,n,nqts
A%abcd A! n@6 A?dec B=tr B! n@1 B?qst B! A!|abcd,abcdn,abcdntr,anbcdtr,anbcd,n
A=ec/ba A! m@- A=a/bde n@1 A! B=rq/s n@- B!|ecba,ecba,encba,nbade,bade,baderqs
B%qrt B! m@8 B%spq A=bacd n@- B~ A!|qrt,qrtm,qrtm,m,mbacd
B%pqr B! A%abce A! B%qsr B! n@0 A%abce B%prst B~ A~|pqr,pqrabce,qsrabce,nqsrabce,nabce,n
B=p/rst B! m@- B=qr/t B! A%abed n@- A! A%bcde B=_/pqs A! B!|prst,prst,tqr,tqr,tqrabed,tqrbcde,bcdepqs
B%rqps B! B~ A%abcde A! n@7 n@-|rqps,_,abcde,abcden,abcde
B%rtqps B! B%pqst B! A=ceba A! A=ae B~ A!|rtqps,pqst,pqstceba,ceba,ae
A%ebac A! n@4 B=_/sqrp A~ B!|ebac,ebacn,n,nsqrp
B=prtq B! B=pst m@- A=baced n@- A! B!|prtq,prtq,prtq,prtqbaced,pstbaced
A=ab/_ A! A=_/bcd B=trq B! A=ac/_ A!|ab,abtrq,atrqc
B=qr/st B! n@7 B~ A=eda A!|qrst,qrstn,n,neda
A=bcde/_ A! A=abc/d m@7 A=ba/c n@6 A!|bcde,bcdem,bcdemn,bmnac
A=abcd A! B=tq A=a m@- n@1 b@2 a> m@7 B=pr n@6 B! n@1 A!|abcd,abcd,anbcd,anbcd,nbcd,nbcdm,bcdmn,bcdmnpr,bncdmpr,nmpr
A=baec A! B?prs A=bcde B! n@2 B=tp B! B=strp m@- m@0 A! B!|baec,baec,banec,banectp,banectp,mbanectp,mbnctpde,mbncstrpde
A=- A! A~ B=pqr m@4 m@4 B=prst B!|_,_,m,m,mprst
A=ae/_ A! B=rtq A=- B=- B! B?pqrst m@- A! A=_/abde B! A!|ae,ae,ae,_,_,abde
B=- B! A=ce/db n@3 m@8 m@6 B=- B! A!|_,n,nm,nm,nm,nmcedb
A%bde A! B=r B! A%be A!|bde,bder,ber
B=stqp B! B=- B~ A%deabc A!|stqp,_,deabc
B%sqpt B! A=cdae B%pqrt m@5 B%pqt A=dbeca m@6 A=aedc n@7 m@1 B! m@- A!|sqpt,sqptm,sqptm,sqptmn,smqptn,pmqtn,pqtn,pqtnaedc
A%abde A! B=pqrst m@0 B! B~ n@5 A%bca A!|abde,mabde,mabdepqrst,mabde,mabden,mbcan
A=ad A! n@- A?ebd A=ebad A!|ad,ad,ebad
A=abde A! A=- A! B?pqrs B%rpst A=- A! B!|abde,_,_,rpst
A=abde A! A=abc B?prt A! B!|abde,abc,abc
B=pqrt B! A%badce A%dab m@8 B=tsqp B! m@3 A%edb m@5 A! A%acde A!|pqrt,pqrtm,tmsqp,tsqmp,tsqpm,tsqpmedb,tsqpmacde
B=p/_ B! B=p/qst B=tspr/_ m@1 A=e/b n@3 A! B! A=cbe/_ A!|p,pm,pmn,pmneb,tspmnebr,tspmncber
B=srt B! B~ A=- A! m@8 A=acde A!|srt,_,_,m,macde
B=- B! B=tp B! A?acbd B=pqst B=qrs n@6 n@5 A=ab/cd n@0 A! B!|_,tp,tpn,tpn,ntp,ntpabcd,nabcdqrs
A=eabd A! A=- A~ B?prst m@4 n@1 B!|eabd,_,m,mn,mn
B=qs/_ B! B?srq m@6 n@8 m@6 B! B=qrst/_ B~|qs,qsm,qsmn,qsnm,nm,nm
A=bcd A! n@- m@- n@1 B=rqsp B!|bcd,bcd,bcd,bncd,bncdrqsp
B=qrst B! A%abce m@1 B?tqspr m@1 B! A!|qrst,qmrst,qmrst,m,mabce
A?bc A! m@3 n@1 A=acde A=abe A! n@- m@0 n@5 B=tprq A=bcde B! A!|_,m,mn,mnabe,mabe,mabe,maben,mabentprq,mbcdentprq
A%abcd A! A?be A! n@6 A%ecd n@- m@4 B%qt A~ m@- B!|abcd,_,n,_,m,m,_,qt
B=tqs B! A=cbd A! B=prst B! B=rqtps A=ab B=qstrp B! A=dbc B=qrsp A! B!|tqs,tqscbd,prscbdt,qscbdtrp,qsdtrpbc,qdrspbc
B=qst B! B~ m@- n@3|qst,_,_,n
B=- B! n@2 B=- A=acde A=adce m@1 B! A=dabe B=trps B! A!|_,n,nm,nm,nmtrps,nmtrpsdabe
B%rst B! A=bcd/e A=_/ebdac n@4 B%qrst n@- A=ebc/_ B! B~ m@4 A!|rst,rstn,rst,qrst,_,m,mebc
B=_/tspq B! A=acd B=prs/_ A=abde B! A=cde B=r/qs m@7 B=- A! B!|tspq,prs,prsm,prsmcde,mcde
B%qst B! B%qsr B%qtrs B! B%pqst q@0 n@4 A=cde B! n@3 B?pqrst A! B!|qst,qtrs,qtrs,qtrsn,pqstn,pqsnt,pqsntcde,ncde
A=abde A! n@2 m@2 B=- A=abcde B! A!|abde,abnde,abmnde,abmnde,abmncde
A?bc A! A=- B%qst A~ B!|_,_,qst
A=cbea A! B%pqrs B%qpst m@- B%pst A=adb B%pqrs B! m@6 A! A=ceb B%pqrst B! A!|cbea,cbea,cbeapqrs,cbeapqmrs,apqmrsdb,apqmrsdbt,pqmrscebt
A=- A! A=abcd A! m@- A~ B=- B!|_,abcd,abcd,_,_
B=- B! A=dbec B=qtp A! A~ B~ n@-|_,dbec,_,_,_
B=pq/rst B! B=- B~ n@- m@8 m@6 A=bcde A!|pqrst,_,_,m,m,mbcde
A=abce A! n@6 B=tp B=psr m@- A=cdabe m@3 B! A!|abce,abcen,abcen,abcmen,abcmenpsr,cmdabenpsr
B=qt B! m@- n@1 m@3 A=bdec A=dbace B~ A!|qt,qt,qnt,qntm,nm,nmdbace
A?bce A! A%cd A! A~ m@7 B=- m@6 B!|_,cd,_,m,m,m
A%bae A! B=stprq A%dabc B! m@6 B=prst A~ p> B!|bae,baestprq,baestpmrq,stpmrq,stmrq,mrst
A%abcde A! A%abe B%rt m@7 A~ m@1 B!|abcde,abcdem,m,m,mrt
B=- B! n@- A=abce n@3 B~ n@8 A! A=bcda a@3 A!|_,_,n,n,n,nabce,nbcae,nbcda
A=bcd A! B%pqrst B! B%ptrq B!|bcd,bcdpqrst,bcdptrq
A=acbd A! B=pqr B! A=ecadb A!|acbd,acbdpqr,ecadpqrb
B=rpstq B! B=qtr A=abce B=qrs B=srt A! B!|rpstq,rpstqabce,srtabce
A=ab/cde A! B=pqrst B! m@- B=- B!|abcde,abcdepqrst,abcdepqrst,abcde
B?psqtr B! B?spqr B! B=pqrs n@8 B! A%bc B=- B! A!|_,_,n,npqrs,n,nbc
A=cbde A! n@2 n@0 A=aecb A~|cbde,cbnde,ncbde,n
A=ab A! A=adce m@- m@4 m@5 A! A~ n@7 B=_/s B!|ab,ab,abm,abm,amdce,m,mn,mns
A=abc A! B=qrts B=pt A=abcd B! m@4 A=ace A!|abc,abcpt,abcpmt,acpmte
A=abc/e A! m@6 B=_/rqt B! A=a/bcde A!|abce,abcem,abcemrqt,abcdemrqt
B=pqrst/_ B! B?rqsp n@1 B~ m@1|pqrst,pnqrst,n,nm
A=acd A! n@0 A~ B%r B!|acd,nacd,n,nr
A?abce A! B%qrt B! B~ m@-|_,qrt,_,_
B%pqrt B! B~ A%acde n@4 A%bcd A!|pqrt,_,n,nbcd
B=pq/rst B! B=q/rt n@1 B?spqr A=abce B?qr B=tp/rsq A! n@3 B!|pqrst,pnqrst,pnqrstabce,pqrnstabce,tprnsabceq
A=bc A! A=baedc B=pqr m@- B! A!|bc,bc,bcpqr,baedcpqr
B%prq B! A=ab A=acde B%srp m@- A! B!|prq,prq,prqacde,srpacde
B=prst B! n@1 A%abd B=- B! n@- B=t A! A%abe B! n@- A!|prst,pnrst,n,_,abd,abdt,abdt,abet
A=bcd/e A! n@- B%tsr A~ B! n@-|bcde,bcde,_,tsr,tsr
B=_/pst B! m@0 B=p/_ A=acd/e B~ A! A~ m@-|pst,mpst,m,macde,m,_
A=bdec A! B?sqr B=pqrst B=- m@5 B! A=ca B=r m@0 m@- A=abde B! A!|bdec,bdecm,bdecm,mbdec,bdec,bdecr,abder
A=abc/_ A! m@7 A=- n@- A~ n@2 B=qrst B! B=pr B!|abc,abcm,abcm,m,mn,mnqrst,mnpr
B%prq B! A%bda A! A%ec n@7 B%pqrs A%abde A! A%edc n@- A! B!|prq,prqbda,prqbdan,prqabdne,prqabde,prqedc,pqredcs
B=prt B! n@- A=dbc B=tsq A! m@2 n@8 A=abcde A! B!|prt,prt,prtdbc,prmtdbc,prmtdbcn,prmtabcnde,mtabcndesq
B=- B! B=rs/qpt A%adb A! A%abdc A! B! A~ B=pq/sr B!|_,adb,abdc,abdcrsqpt,rsqpt,pqsr
B=pqs B! B~ A%ecda n@4 A! n@- n@5|pqs,_,n,necda,ecda,ecdan
B=s/rqpt B! A=dcab B=ts/_ n@5 n@0 A! B!|srqpt,srqptn,nsrqpt,nsrqptdcab,ntsdcab
B=- B! n@- B=- A=abde/_ A! A~ m@6 m@4 B!|_,_,abde,_,m,m,m
A=bdec A! A=abd A~ B=rsp B?rqpts m@- n@- B! m@5|bdec,_,_,_,_,m
B=st B! B?tpqrs n@3 B=qt A=dec n@3 A! B! A~ n@6|st,stn,stn,stndec,qtndec,qtn,qtn
A=eba/_ A! A=e/a B=- n@- e> n@8 m@2 a@0 A! B!|eba,eba,ba,ban,bamn,abmn,mna,mna
A?abd A! m@8 m@5 A=bd A! B=prst B!|_,m,m,mbd,mbdprst
B=ps B! B=pq B! B=sr n@2 B! B=tspqr B! B~ A=bdea A!|ps,pq,pqn,nsr,ntspqr,n,nbdea
A=bcd A! A=abcd B=qtps B! n@5 A! m@- B=pqrst m@0 B!|bcd,bcdqtps,bcdqtnps,abcdqtnps,abcdqtnps,mabcdqtnps,mabcdnpqrst
B%qrs B! A=a B?pqst B%pqrs m@5 A! A=bcaed A! B!|qrs,qrsm,qrsma,qrsmbcaed,pqrmbcaeds
B=q/s B! m@7 m@6 n@3 B=_/prst n@- A=ace B~ m@7 n@5 A!|qs,qsm,qsm,qsmn,qsm,m,m,mn,mnace
A%c A! B%pqrs m@1 A%abde n@2 A! A%abce B! A!|c,cm,cmn,amnbde,amnbdepqrs,amnbcepqrs
A%deca A! A~ B%rps B!|deca,_,rps
B=rps B! n@1 n@- B=s A=abcde A=ac B! A!|rps,rnps,rps,s,sac
A=- A! B=qst A?eac B! m@- A~ B=pqrst B!|_,qst,qst,qst,pqrst
A=eab A! n@- n@5 B=pqrs A=acde A=abcd A! A=dea B! B=qrs A! B!|eab,eab,eabn,abncd,abncdpqrs,ndpqrsea,ndqrsea
A?acde A! B=_/ts n@5 A~ n@4 B!|_,n,n,n,nts
B%trsp B! B%pqrs A=cbeda B%pqrt n@3 n@8 B~ A!|trsp,trsnp,trspn,n,ncbeda
A=- A! A=abe B%pqrt n@7 A=abcde A! m@5 B!|_,n,nabcde,nabcdme,nabcdmepqrt
A%bc A! A%abcde A! B=_/rqts A%ca B! A!|bc,abcde,abcderqts,carqts
B=- B! n@0 A%ab n@- B=pt m@7 A%abcde n@4 n@7 B! A!|_,n,_,m,mn,mn,mnpt,mnptabcde
B%pqrst B! B%qtps B%pst A=cde A?dacb m@4 m@- A=abcd n@6 B%pt B! B%pqrst A! B!|pqrst,pqrsmt,pqrst,pqrstn,ptn,ptnabcd,pqnabcdrst
A=bcde A! B?qrs B! A=edb A! A=bae m@- B%psrq A=acd n@- A! B~|bcde,bcde,edb,edb,edb,acd,acd
A?cae A! B=rp n@6 B=prt n@2 B!|_,n,n,nprt
B=trp B! n@- B=- A=abcd B~ m@1 A!|trp,trp,_,m,mabcd
B=prst B! A=c/de A! B=pqr n@- B! B=pst B!|prst,prstcde,prstcde,pqrcde,pcdest
B=pr/t B! m@2 m@4 B~ A=cdea n@7 A!|prt,prmt,prtm,m,mn,mncdea
A=dbc A! B=pqrt m@6 A=de A=bcde B! A!|dbc,dbcm,dbcmpqrt,bcmpqrtde
B=- B! B=rpsq A=da/_ n@0 n@- B! A!|_,n,_,rpsq,rpsqda
A=ebc A! B=pqst m@0 B! A=bce n@3 B=- A=ceb A~ B!|ebc,mebc,mebcpqst,mebncpqst,mnpqst,mn
A=- A! B%rst B! m@3 B%pqr n@4 A~ m@3 m@- t@0 n@5 B!|_,rst,rstm,rstmn,rstmn,rstmn,rstn,trsn,trsn,rpqn
A%abcde A! m@1 B=tqsp n@8 B! A~ n@0 n@- n@- m@0|abcde,ambcde,ambcden,ambcdentqsp,mntqsp,nmtqsp,mtqsp,mtqsp,mtqsp
B=pqrs B! m@2 B=rtps B! A=edacb n@7 A!|pqrs,pqmrs,mrtps,mrtpsn,mrtpsnedacb
A=cedab A! A=cea n@4 A=bdce A! A=abde A! A=edab B%ps n@7 A! B!|cedab,cedanb,nbdce,nabde,abden,endab,endabps
A%abc A! m@4 A%abde B=qrs B! A~|abc,abcm,abcmqrs,mqrs
B=- B! A=cab B=pqrst m@2 A! A=abde m@5 B! A!|_,m,mcab,cabm,cabmpqrst,abmpqrstde
B=prt B! A=a/_ m@0 m@- B?qts m@7 n@- n@5 A! B! m@2|prt,mprt,prt,prtm,prtm,prtmn,prtmna,mna,nam
A=c/dab A! n@5 n@8 A=_/b A=- B=_/srqp B! A!|cdab,cdabn,cdabn,cdabnsrqp,nsrqp
B=qr/st B! B=prs/_ n@5 n@- A=bd B! A!|qrst,qrstn,qrst,prs,prsbd
B=qrpts B! n@7 m@- A%abde B=tsrp B~ n@3 A!|qrpts,qrptsn,qrptsn,n,n,nabde
A=cdeba A! n@1 A=abc n@8 B=psq/tr A=dbc A=- A! m@3 B=r/s B!|cdeba,cndeba,cdeban,n,nm,nmrs
B=stpr B! B=pqst B=- B! B=spt m@- B!|stpr,_,_,spt
B=rsqp B! n@4 n@0|rsqp,rsqpn,nrsqp
B=sqtp B! A=_/eda A! B=qtr A=a/bcde m@- q@6 A~ B!|sqtp,sqtpeda,sqtpeda,stpedaq,stpq,tqr
A%aecbd A! m@6 n@7 A?beac e@8 A~|aecbd,aecbdm,aecbdmn,acbdmne,mn
A=eda A! B=pqrs A=acde a> A! m@6 B=s B!|eda,ed,cde,cdem,cdems
B=pqrst B! B=rst m@5 A=_/abc B=rsqp m@4 n@5 A! s> m@- A=_/bade A=abc/de B! A!|pqrst,pqrstm,pqrsmt,pqrsmnt,pqrsmntabc,pqrmntabc,pqrntabc,rnabcqp,rnqpabcde
B=tr B! B=qrst n@4 t@2 B! A=adbc A!|tr,trn,rnt,qrnst,qrnstadbc
B=_/pqrs B! m@8 B=pqrs/t B! m@- m@-|pqrs,pqrsm,mpqrst,pqrst,pqrst
B=qprt B! A=abce A! A=acde n@4 m@- A!|qprt,qprtabce,qprtnabce,qprtnabce,qprtnacde
B=stq B! B=qs A=ab/ce n@- B! A! A=bdc/ae A! m@- m@-|stq,stq,qs,qsabce,qsbaedc,qsbaedc,qsbaedc
A?abc A! B=- A=abcde A~ B!|_,_,_
A=a/bcde A! B=pqrst B! B=pst B~ n@-|abcde,abcdepqrst,abcde,abcde
A=acedb A! n@4 B=pqrst m@5 m@1 B!|acedb,acednb,acednmb,amcednb,amcednbpqrst
B=_/pqrt B! m@- B~ m@1 A%abe A!|pqrt,pqrt,_,m,mabe
B%qrt B! B?qp A=_/abe n@1 A=_/dae A=cabe/_ A! m@6 B! A=d/_ A!|qrt,qnrt,qnrtcabe,qnrtcambe,ncambe,nmd
B=pstq B! m@8 B=prs m@1 B! A%bca B=tp m@- B! B=- B! A!|pstq,pstqm,pmstq,pmrs,prs,tp,_,bca
B%pst B! B?pqrt B%rqts B! B%rt B!|pst,rqts,rt
B%st B! A%a B%pqst A%be B! B%pr B! A! B%tr A%bc B! A!|st,pqst,pr,prbe,trbe,trbc
B=pqr B! n@1 A=_/acde n@4 n@8 A!|pqr,pnqr,pqrn,pqrn,pqrnacde
B=pqt B! B=pqt A=adb A! m@- B!|pqt,pqtadb,pqtadb,pqtadb
B=pqst B! B=qsrtp B~ A=cdeb n@2 A!|pqst,_,n,ncdeb
A=bce A! A=abc n@7 B?sq B! B=_/pstq B~ e@6 A!|bce,bcen,bcen,bcen,bcne,abcn
B=prs B! m@5 A=abd B=sptr A! B=psr A=eca B~ A=bce m@- A~|prs,prsm,prsmabd,mabd,abd,_
A%abcde A! B%rqstp A%abcde B! n@5 d> n@7 A!|abcde,abcderqstp,abcdenrqstp,abcenrqstp,abcerqsntp,abcerqsntp
B=prst B! B=stqpr B~ A%acbe A! A%abcd A!|prst,_,acbe,abcd
A=aebd A! A=bce B=- B! B=_/pqrst B! A!|aebd,aebd,aebdpqrst,bpqrstce
B=pqrs/t B! B=_/qrst m@5 B! A%deabc B=t/_ m@5 B=pqr/t B! A!|pqrst,pqrstm,qrstm,qrstm,tmpqr,tmpqrdeabc
A%d A! A%abc A! n@3 A%bdcae A!|d,abc,abcn,bdcnae
A=dca A! B=rst B=qtpr n@7 n@- A=acde A~ B! n@4 B~|dca,dcan,dca,_,qtpr,qtprn,n
A=a/cd A! B=prst A=_/acde B! A!|acd,acdprst,acdprste
B=pqrt B! m@5 A=- B=prt B~ m@7 A!|pqrt,pqrtm,m,m,m
B=rtsq/p B! A=acd/e A! A=ab/cd B=qst/_ A! A=abe/_ A! B!|rtsqp,rtsqpacde,rtsqpabcd,rtsqpabe,qabest
B=ts/prq B! m@7 A=bcde B=t/prsq A! B! n@7 A=bd B~ A!|tsprq,tsprqm,tsprqmbcde,tprsqmbcde,tprsqmbncde,mbncde,mbnd
B%pqrt B! n@2 A=edbac A! A=- A=ae A!|pqrt,pqnrt,pqnrtedbac,pqnrtae
B=pqr B! A=cd n@5 B?r A=acde B! A!|pqr,pqrn,n,nacde
B=psq B! B=pqrt n@- m@1 B! m@- B=qtp B!|psq,psq,pmsq,pmqrt,pqrt,qtp
A=- A! m@- m@8 B?rqt A=a/_ B! A!|_,_,m,m,ma
A%cbd A! A%de A%aedcb n@3 n@- A! B%r B!|cbd,cbdn,cbd,aedcb,aedcbr
B=prsq B! B=- B~ n@4 n@- A=edc A!|prsq,_,n,_,edc
B=prt B! A%acde B=ts n@1 n@0 B=pqrst A! B!|prt,pnrt,nprt,nprtacde,npqrstacde
B?qrst B! B?tr m@3 B%q n@4 m@1 B%trsq m@3 B!|_,m,mn,nm,nm,nmtrsq
B%pqt B! n@7 B%prst m@- q@2 A%bdcea m@4 m@4 A! A%bd A! B!|pqt,pqtn,pqtn,ptqn,ptqnm,ptqnm,ptqnmbdcea,ptqnmbd,psrnmbdt
B=trq/_ B! m@1 B~ A=abcd n@5 A! n@2 A=ad A!|trq,tmrq,m,mn,mnabcd,manbcd,mand
B=- B! A=ceb n@1 B=qrs B! A!|_,n,nqrs,nqrsceb
A%abde A! A%cabd A! A%e B=pqrs B! A~ B=- B! m@0 B=prst B!|abde,cabd,cabdpqrs,pqrs,_,m,mprst
B=sp/t B! B~ A=ecbda A! A=eadb A! A?ce n@8 A!|spt,_,ecbda,eadb,eadbn,n
B=qrt B! m@8 B=psqr n@- n@1 B=qsrtp A%bca A! B!|qrt,qrtm,qrtm,qnrtm,qnrtmbca,qnsrtmbcap
B%pqst B! B%prs A%aceb B! A! n@-|pqst,prs,prsaceb,prsaceb
B=rpqt B! A=dce B=rst A=ae m@5 B=rptq A! B! B=- B!|rpqt,rpqtm,rpqtmae,rptmaeq,mae
A?cdeb A! A%edacb A! B%rst A%bacde B! A~ m@-|_,edacb,edacbrst,rst,rst
A=_/ecdb A! A~ B%tsp B! m@7 B%pqs n@8 n@- B~|ecdb,_,tsp,tspm,tspmn,tspm,m
A=bad A! n@8 m@4 m@6 A=abecd d@8 B=prst B! A!|bad,badn,badnm,badnm,banmd,banmdprst,anmbecdprst
B=q/rst B! m@8 B=pt/r r@5 A=ade/_ n@6 B! n@1 A=beadc/_ B=tqpsr/_ B! A!|qrst,qrstm,qstmr,qstmrn,mrnpt,mnrpt,mntqpsr,mntqpsrbeadc
A%bcd A! n@3 A%cab A! m@- B=sq B! m@0 B?tsrq A%abcde A! B!|bcd,bcdn,cabn,cabn,cabnsq,mcabnsq,mabcnsqde,mabcnde
A=_/c A! B=pqt m@8 B?pqst m@- A=e/ad B! A!|c,cm,c,c,ead
A=dacbe/_ A! n@7 A=dbc/_ B%qt B! A!|dacbe,dacben,dacbenqt,dbnqtc
B=spq/_ B! B=prst/_ B=_/qpt n@7 n@0 n@8 A%cde A! B!|spq,spqn,nspq,spqn,spqncde,ncdeqpt
A=abc A! A=dbc m@5 B=_/prt A! B!|abc,abcm,dbcm,dbcmprt
A=abcde A! A=bade A=cead A!|abcde,cead
B%pqrt B! B%qr A=bde n@5 B%q A! A=ebdc e> B%stprq m@- B! A!|pqrt,pqrtn,pqrtnbde,pqrtnbd,pqrtnbd,stprnbdq,stprnqbdc
A=ab/cde A! A~ n@7 B%qrst B!|abcde,_,n,nqrst
B%pq B! B%rpts m@2 B! A%abcde m@- A!|pq,pqm,rpmts,rpts,rptsabcde
B=pt B! B~ n@8 A=cba n@0 n@3 n@1 A!|pt,_,n,n,n,n,ncba
A%aebcd A! m@2 m@4 A%ade B=_/ps n@4 n@- A~ m@2 n@4 B!|aebcd,aembcd,aebcmd,aebcnmd,aebcmd,m,m,mn,mnps
B=prs B! B=tsrpq B! m@4 m@-|prs,tsrpq,tsrpmq,tsrpq
B=prt B! n@- m@- A=adeb m@6 A! B=rt m@2 B!|prt,prt,prt,prtm,prtmadeb,prmtadeb,rmtadeb
B=pqr B! B~ A=abde A! m@7 A=deb n@0 e@6 A!|pqr,_,abde,abdem,nabdem,nabdme,ndmeb
B=sp/_ B! B=- m@- n@- A=_/abcd m@1 B! A!|sp,sp,sp,smp,m,mabcd
A=caed A! B=_/t A~ B! m@7 m@0 m@3 m@7 B=- B!|caed,_,t,tm,mt,tm,tm,m
A%cde A! m@6 m@- A%bcde m@- n@0 A!|cde,cdem,cde,cde,ncde,nbcde
B=tr B! A=ba/c A! n@8 m@0 m@2 A=abc/d A! B~|tr,trbac,trbacn,mtrbacn,trmbacn,trmanbcd,manbcd
A%ebad A! m@1 B%prst m@5 A%cbdae B?pst n@1 A! B!|ebad,embad,ebadm,enbadm,cnbdame,cnbdame
B=prt/_ B! A=_/ab A! B=rp/s B! m@3 B=pq/r A~ m@3 B!|prt,prtab,rabps,rabmps,rmps,rpsm,pmqr
B=ps/rqt B! A=be B=spr/q m@8 A! q@1 n@- B!|psrqt,psrqtm,psrqtmbe,pqsrtmbe,pqsrtmbe,qsmbepr
A=ae A! m@- B=trqp m@5 B! A=bcde A!|ae,ae,aem,aemtrqp,bcdemtrqp
B=ps B! B~ n@1 m@6|ps,_,n,nm
A?abde A! B=pr/s m@8 B! A=d/b A!|_,m,mprs,mprsdb
B=r/ps B! A%cad n@4 m@6 A! B=q/pst B!|rps,rpsn,rpsnm,rpsnmcad,psnmcadqt
B%qtrp B! m@3 A=bdea m@- n@8 n@0 A!|qtrp,qtrmp,qtrp,qtrpn,nqtrp,nqtrpbdea
A%da A! A%cde n@0 B=_/tpsr B! n@- A!|da,nda,ndatpsr,datpsr,cdtpsre
A=_/acbe A! B=pqst n@- A=- A! B!|acbe,acbe,_,pqst
B=qr B! A=abde B=pqrt B=pqrst B=- A! A=ac B! B=qrp B=qs B! A!|qr,qrabde,abde,abdeqs,aqsc
B%prs B! n@1 m@0 m@2 n@7 B%prst B! A=a/bcde m@2 A!|prs,pnrs,mpnrs,pnmrs,pmrsn,pmrsnt,prmsnt,prmsntabcde
A%beac A! B=tsqp A%dcbe A! B! B=tsp s@0 B!|beac,dcbe,dcbetsqp,sdcbetqp,sdcbetp
B=q/rt B! B=p/qrs B! n@5 B=s/t B!|qrt,qrps,qrpsn,nst
B=_/qrst B! B=pq/s n@5 B! B=_/s m@6 B! A%bed A%abdec B=_/qpt A! A?bdca A! B!|qrst,qrstn,snpq,snpqm,snm,snmabdec,snm,nmqpt
A=ad/b A! n@0 A=adc/_ A! n@6 A=abcde/_ A! B%st B!|adb,nadb,nadc,adcn,abcnde,abcndest
A=- A! n@- n@7 n@6 A=db B?pqrt A! B=tsprq A=acd B! A!|_,_,n,n,ndb,ndbtsprq,nacdtsprq
B=tpr/q B! A=eab A=dbea A! m@5 B=pqt/rs m@8 B!|tprq,tprqdbea,tprqdmbea,tprqdbeam,pdbeamqtrs
B=- B! A=eda/b B~ m@1 m@- A!|_,_,m,_,edab
B=qr/st B! B~ A=dcabe A! n@-|qrst,_,dcabe,dcabe
B=qr B! A=acd/e A=a/cd A! B=- A=c/e n@8 m@5 m@4 m@5 A! B!|qr,qracd,qracdn,qracdmn,qracmdn,qracdmn,qrmnce,mnce
B%pqrst B! B%tqr m@5 B~ m@0 A=_/cde n@- A!|pqrst,pqrstm,m,m,m,mcde
B=pqrst/_ B! B=pr/s n@3 B! A?abcd A!|pqrst,pqrnst,prns,prns
B=t/srq B! B=ps/t B! A=adb/e A!|tsrq,pst,pstadbe
A=bce A! A=acd m@- B?pst A~ B=qps B!|bce,bce,_,qps
A=abcd A! m@2 A~ B?pst B!|abcd,abmcd,m,m
A%cde A! A%abcd B=pqrs A! B! B=prt A%abde B! A!|cde,abcd,abcdpqrs,abcdprt,abdeprt
B=trq B! m@6 m@1 m@1|trq,trqm,tmrq,tmrq
A=abce A! m@0 m@0 B%tqsr B!|abce,mabce,mabce,mabcetqsr
B%pqs B! B%rstq B! B%qrs A?dceab B~ A!|pqs,rstq,_,_
B=rs/t B! B=str/_ m@7 B=- m@2 A=ce B! A!|rst,rstm,rsmt,m,mce
A%ade A! A%deac A%acbde A%cab B=rst m@- B! d> A!|ade,ade,aderst,aerst,cbrst
B%prst B! m@5 B%qts A%cade A! A~ B!|prst,prstm,prstmcade,prstm,qtsm
A=a/bcd A! A=b/de A~ m@- n@1 m@8 m@0 B%ptq B!|abcd,_,_,n,nm,mn,mnptq
A=edcab A! B=t A~ B! B=prst m@2 B!|edcab,_,t,tm,prstm
B=trqs B! m@6 n@6 B=qp m@- B! A=abce A! A=be n@0 A!|trqs,trqsm,trqsmn,trqsn,qnp,qnpabce,nqpabce,nqpbe
A=- A! A=eca A! A=- A~ m@1|_,eca,_,m
B%rsqpt B! A=bec A! A=deba B%prs B! A!|rsqpt,rsqptbec,prsbec,prsdeba
A=ade A! m@3 B%prqs m@- B! A=a B~ A!|ade,adem,ade,adeprqs,ade,a
B=q/st B! B=pqs/t A=bd B! A!|qst,pqts,pqtsbd
A=dcbe A! B=_/pqs A=bdaec m@- m@2 B=qsr/_ m@7 n@2 m@8 e@6 A! B!|dcbe,dcbe,dcmbe,dcbem,dcnbem,dcnbem,dcnbme,nbmdaec,nbmdaecqsr
B=qrst/_ B! A%abed B=qtpsr/_ B! m@2 m@8 B=qr/s B! A!|qrst,qtpsr,qtmpsr,qtpsrm,qrms,qrmsabed
A=_/ac A! B=pqrst A=aebc/_ m@0 A=ace/_ A! B!|ac,mac,mace,macepqrst
A?acde A! A=abce n@7 B?pqst B! B%tsq B! A!|_,n,n,ntsq,ntsqabce
A=dace A! A=bcad B=p A! n@- A=abcd B! A!|dace,bcad,bcad,bcadp,abcdp
B%pst B! m@- B%rqtp B! n@6 B%pqt B!|pst,pst,rqtp,rqtpn,pqtn
B=qrs/t B! n@8 A=abce m@- A! A=ade A=ade A! B=_/sqp B!|qrst,qrstn,qrstn,qrstnabce,qrstnade,nadesqp
B%srqt B! B~ A%cebd A! A%edb A~|srqt,_,cebd,_
A=b A! m@7 A=cad B?pst A! B!|b,bm,mcad,mcad
B=tps B! m@4 A=abde n@2 B=rpst A! A=- B=prt B! B~ A!|tps,tpsm,tpnsm,tpnsmabde,pnmabdert,nmabde,nm
B%pqr B! B%prt B! A=abcde B~ n@7 m@1 A!|pqr,prt,_,n,nm,nmabcde
B=pqts/_ B! A%bcd m@- B=q/rts q@8 B! B=q/rs n@4 B=_/pqrs B=- A! B!|pqts,pqts,ptsq,qrts,qrtsn,qrtsnbcd,nbcd
B%rqt B! A%bce A%ebca A!|rqt,rqtebca
B%pqst B! m@0 B%qrts n@3 A=bc/_ A! A=dec/_ B! A!|pqst,mpqst,mpqnst,mpqnstbc,mqrntsbc,mqrntsdec
A%edab A! m@2 A%acde n@1 A~ B=qt B!|edab,edmab,endmab,nm,nmqt
B=qt B! B=qtpsr A=acde B! n@- n@7 A=ab m@4 A!|qt,qtpsr,qtpsr,qtpsrn,qtpsmrn,qtpsmrnab
B=rs B! m@2 B=trq B! B=qrst B!|rs,rsm,trmq,mqrst
A=ad/e A! n@1 B=pqst n@0 B! A=ae/_ A~ m@2|ade,ande,nade,nadepqst,npqst,npmqst
A=eacd A! A=- m@6 m@8 A!|eacd,eacdm,eacdm,m
A%ceba A! A%e A~|ceba,_
B=- B! B=ptr B! B=pqrst m@- B=- A%deac m@- B~ A!|_,ptr,ptr,ptr,_,deac
A%de A! B=qrt n@4 B!|de,den,denqrt
B%s B! B~ n@1 m@1 n@0|s,_,n,nm,nm
A=edca A! n@3 A?acde A! B=qtsr m@- B!|edca,edcna,n,n,nqtsr
A=eda A! B%pq B! B~ m@0 n@2 A=abced A!|eda,edapq,eda,meda,menda,mnabced
A=cedb A! A?ebdac m@2 A!|cedb,cemdb,m
B=pst B! B~ n@3|pst,_,n
A=cabe A! A=bace A=acde m@6 A!|cabe,cabem,acdem
B=pqrs/t B! A=a/cde n@1 n@7 m@7 A!|pqrst,pnqrst,pqrstn,pqrstnm,pqrstnmacde
B=_/pqrst B! B~ m@5 n@8 A=_/bce A!|pqrst,_,m,mn,mnbce
A=abce A! m@- B%pqrst m@1 B!|abce,abce,ambce,ambcepqrst
B=qr/st B! A=bdc B=pqrs/t A! A~ B!|qrst,qrstbdc,qrst,pqrts
B%t B! A=bce B~ A! m@- A~ n@0|t,_,bce,bce,_,n
B%sqrp B! m@6 B~ A%db A!|sqrp,sqrpm,m,mdb
A=cbad A! A=bcd B=tq/pr B! A! m@7 B=rst/_ B!|cbad,cbadtqpr,bcdtqpr,bcdtqprm,bcdrstm
B=sprtq B! m@3 B=st t@3 t@3 m@7 B! A%abd n@3 n@4 A!|sprtq,sprmtq,sprtmq,sprtmq,sprtqm,stm,stmn,stmn,stmnabd
A%abcde A! n@- B=rt m@- n@6 B! B=qtrs A%abcde n@- A! B!|abcde,abcde,abcde,abcden,abcdenrt,abcdert,abcdert,abcdeqtrs
A=be/c A! n@7 A=cd/e m@6 B%qs n@2 A~ B!|bec,becn,becnm,bencm,nm,nmqs
B=pr/tq B! B=p/_ B=tsp/_ B~ A=abc A!|prtq,_,abc
B=pqrs B! B~ m@4 m@4 m@7 n@-|pqrs,_,m,m,m,m
A=_/ecd A! A=a/dc A! m@- A~ B=pqrs B!|ecd,dac,dac,_,pqrs
A%dcb A! m@- B=- B! A~ m@1 B?tpq m@- n@0 B=tpq B!|dcb,dcb,dcb,_,m,_,n,ntpq
A=bcde A! A=abde A~ m@7|bcde,_,m
B=_/qrps B! m@5 m@5 A=abde n@5 B=prs/t B! n@1 B~ A!|qrps,qrpsm,qrpsm,qrpsmn,mnprst,mnprst,mn,mnabde
B=ptrs B! m@- A=- B~ A!|ptrs,ptrs,_,_
B%rqpt B! m@- A%dbe B%rqst n@2 A! B!|rqpt,rqpt,rqnpt,rqnptdbe,rqnstdbe
A=_/abc A! A~ m@- B=rs m@6 B! B=rt B!|abc,_,_,m,mrs,mrt
A%acde A! B=prt B! A%cdeb B=pqrt e@2 B! A!|acde,acdeprt,acedprt,acedpqrt,cdbepqrt
A=bde A! m@- A=abcd B%rpst A! B!|bde,bde,abcd,abcdrpst
A%cebd A! A%bad n@0 A! A%abe A%abcd A!|cebd,ncebd,nbad,nabcd
B=- B! n@3 A=- m@- A=cde A! B=t/_ m@- B! A=dba m@5 B~ A!|_,n,n,ncde,ncde,ncdet,ncdetm,ncdem,ndmba";

        private const string R1 = @"A=de A! A=e B=qrst B! m@5 A! B=rt m@- B~|de,deqrst,deqrsmt,eqrsmt,eqrst,e
A=de A! A=abce B=rst m@4 B! B=trps n@- B! A!|de,dem,demrst,demrst,demtrps,abcemtrps
A=abe A! n@6 B%qptr B%tpsrq B%rptq m@1 A=ab B%qs A! B!|abe,aben,amben,ambn,ambnqs
A%ba A! A%edb B=tp B! B=ptr B! m@4 A!|ba,batp,baptr,baptmr,edptmrb
A%beac A! B=qs A%bd B! B=pq B~ n@- A! A%dec n@- A!|beac,beacqs,beac,beac,bd,bd,dec
A=abde A! n@- A=abcd B=pq/s n@- B! A=ce B=pr/st B! A!|abde,abde,abde,abdepqs,abdepsrt,cepsrt
A=bcae A! n@6 A=_ B=rq n@- A=acde A! A=ecb B! A!|bcae,bcaen,bcae,acde,acderq,erqcb
A%abcd A! n@4 B%tsq A%be A! A%ace e> B! A!|abcd,abcdn,ben,bn,bntsq,antsqe
A=cdae A! A=_ n@4 B=qtpr m@2 n@7 B=rq m@8 B! A!|cdae,cdaen,cdmaen,cdmaen,cdaenm,cdaenmrq,nmrq
A%cabde A! B%pqrs m@- B! m@- B%tqsp m@- B! A%abc A!|cabde,cabde,cabdepqrs,cabdepqrs,cabdepqrs,cabdetqsp,abctqsp
A=abc A! B%prt n@6 A=abd m@3 A! B!|abc,abcn,abcmn,abmnd,abmndprt
A=aebd A! A=eabd n@8 n@3 A!|aebd,aebdn,aebnd,eabnd
A=acd A! B=qrp m@8 n@4 A=cb m@2 n@- B! A!|acd,acdm,acdmn,acmdn,acmd,acmdqrp,cmqrpb
A%cdaeb A! n@3 B=pqrt A%abcde m@2 A! B!|cdaeb,cdaneb,cdmaneb,abmcnde,abmcndepqrt
A=abce A! A=abcd B=rst A=ae B! B=srpq A! A=acdb A! B!|abce,abcerst,aerst,arstcdb,ascdbrpq
A%abce A! A%abd A%abce n@6 B=ps/_ A! B=p/qrt m@- A%dcae A! B!|abce,abcen,abcen,abcen,dcaen,dcaenpqrt
A=eac A! A=abde m@8 B=qrs A! B! B=pqrst B!|eac,eacm,ambde,ambdeqrs,ambdepqrst
A=acd A! n@- A=dab n@7 n@8 m@6 B=qrst B! B=qrts A! B!|acd,acd,acdn,acdn,acdnm,acdnmqrst,dnmqrstab,dnmqrtabs
A=dbac A! B=qrst A=be B! m@8 n@- A!|dbac,dbacqrst,dbacqrstm,dbacqrstm,bqrstme
A=abd A! A=deabc A! B=rpqs B!|abd,deabc,deabcrpqs
A=dae A! B?srtq A=cabe B! A! m@2 B=srp B~|dae,dae,cabe,cambe,cambe
A=bac A! A=adb n@6 A=ebdac B%pqrt B! A!|bac,bacn,bacnpqrt,ebdacnpqrt
A=cbade A! A=abce n@6 B=qst n@1 m@- A! B!|cbade,cbaden,cnbade,cnbade,nabce,nabceqst
A%abde A! B=qpt B! B=tp m@4 B! A%dae n@- A!|abde,abdeqpt,abdemqpt,abdemtp,abdemtp,daemtp
A=abce A! A=dca m@- n@5 n@- n@- A! m@-|abce,abce,abcen,abce,abce,dca,dca
A%abcde A! n@1 B=qrst/_ B! m@- m@- B=_/rsp n@- B~|abcde,anbcde,anbcdeqrst,anbcdeqrst,anbcdeqrst,abcdeqrst,abcde
A=bcd A! n@5 B%pqrs n@- A=bcde m@6 m@2 A=bde d> B%rp B! A!|bcd,bcdn,bcd,bcdm,bcmd,bcm,bcmrp,bmrpe
A=bdac A! A=acde a@7 n@- B=tqr B! B?rtsq A! B!|bdac,bdca,bdca,bdcatqr,catqrde,cade
A=decb A! A=ace A! n@2 n@- A=eac A=daceb c> A!|decb,ace,acne,ace,ae,daeb
A=ceab A! B%tr A=abce A=ce A! B!|ceab,ce,cetr
A=cead A! B=r/s B! A=cde A! A=cbae m@- A!|cead,ceadrs,cdrse,cdrse,crsbae
A=b A! B=pqt B! n@2 B=prst B!|b,bpqt,bpnqt,bpnrst
A=dbac A! A=abcd b@3 n@- A! n@3 A=ac A!|dbac,dacb,dacb,abcd,abcnd,acn
A=e A! A=be B=pqrst B! e@4 A!|e,epqrst,pqrset,pqrsbet
A=deca A! B%pr B! n@2 m@4 B%ps A=ce n@6 B%t m@8 A! B!|deca,decapr,dencapr,dencmapr,decmapnr,decapnrm,cpnrme,ctnme
A%bdc A! A%bcde A! B=pqrs/_ A%abcde n@6 n@4 B! A!|bdc,bcde,bcden,bcden,bcdenpqrs,abcdnpqrse
A=ebdc A! B=prs B?tspqr n@3 m@4 m@7 A=bce B! A!|ebdc,ebdnc,ebdnmc,ebdncm,ebdncm,bncme
A=ced A! n@7 B=rt m@- B!|ced,cedn,cedn,cednrt
A=abcde A! n@- A=ebad c@1 B=pqr/st A! B!|abcde,abcde,acbde,ebad,ebadpqrst
A=abcde A! B%pt B! B%sr B!|abcde,abcdept,abcdesr
A%edcab A! A%cbde m@8 A! n@5 B=pqsr A%cdbe B! A!|edcab,edcabm,cbdem,cbdemn,cbdemnpqsr,cdbemnpqsr
A=acde A! m@1 n@0 n@0 m@3 m@7|acde,amcde,namcde,namcde,nacmde,nacdem
A=abde A! A=bed B%rqps A=cbae n@- B! n@- A=abcd n@2 A!|abde,abde,abderqps,abderqps,abnderqps,abncdrqps
A%cde A! A%ace m@5 n@0 B?qtps A! B!|cde,cdem,ncdem,nacem,nacem
A%abcde A! A%abcde m@6 A! m@4 A%bce A!|abcde,abcdem,abcdem,abcdme,bcem
A=bce A! B=qrt A=dbce m@5 n@- A=bc B! A!|bce,bcem,bcem,bcemqrt,bcmqrt
A=abce A! n@- A=ade n@- a> e@2 A! m@4|abce,abce,abce,bce,bce,de,dem
A%abe A! A%dea n@5 n@- A%bacd B=pt n@3 A! B!|abe,aben,abe,aben,bacnd,bacndpt
A=ace A! A=eacd A=eca A=eca A!|ace,eca
A=ca A! A=aebc B=qtp B! B=rtsp m@6 n@6 m@8 B! A!|ca,caqtp,caqtpm,caqtpmn,caqtpnm,cartspnm,artspnmebc
A=abd A! m@1 B=_/pqr m@2 n@8 B!|abd,ambd,abmd,abmdn,abmdnpqr
A=bcde A! m@1 B=qrst m@4 B! n@0 n@1|bcde,bmcde,bcdem,bcdemqrst,nbcdemqrst,bncdemqrst
A%ecb A! B=tpqs B! B=pqrst B!|ecb,ecbtpqs,ecbpqrst
A=bcda A! A=acde B=rt m@- B! A! B=pqs B=pqst B!|bcda,bcda,bcdart,artcde,apqstcde
A=eacdb A! B=p/q n@- A=bdcea B! A!|eacdb,eacdb,eacdbpq,bpqdcea
A%bdea A! n@0 B=pqrst n@6 A%dab B! B=qtsp B~ A!|bdea,nbdea,bdean,bdeanpqrst,bdean,dabn
A=deb A! B=qtsr A=a m@2 B=pstq B! A!|deb,demb,dembpstq,mpstqa
A=dbce A! B%prt m@- m@1 A=b n@4 A! B!|dbce,dbce,dmbce,dmbcne,mbn,mbnprt
A=abce A! m@5 B=pr B! A=acd e@5 n@4 m@- A!|abce,abcem,abcempr,abcmper,abcmnper,abcnper,acnprd
A=dbae A! B=p/qrst A=acde m@0 m@3 m@3 B! A!|dbae,mdbae,dbame,dbame,dbamepqrst,amcdepqrst
A=abe A! n@6 B=pst A=deabc B! A=bce B=tsqr B~ A! m@8 A=adc A!|abe,aben,abenpst,aben,bcen,bcenm,adcnm
A=cabed A! B=qrps A=de B! B=ptsr A! m@6 m@1 n@2 A=ace B! A!|cabed,cabedqrps,dqrpse,dqrpsem,dmqrpse,dmnqrpse,dmnptser,mnptsacer
A=deac A! m@- m@6 n@- m@4 B%rptq A=bce B%tq B! B%sptqr A! B!|deac,deac,deacm,deacm,deacm,deacmtq,bcmtqe,bcmspetqr
A=cda A! B%st n@7 A=ace A! B! B%qr B! B~|cda,cdan,ance,ancest,anceqr,ance
A%ace A! B=pqs A%bde B! B=sq B! A!|ace,acepqs,acesq,bdesq
A=bce A! B=sqtrp m@2 A=deb B! B~ b@4 A!|bce,bcme,bcmesqtrp,bcme,cmeb,mdeb
A=acde A! B=qpr/_ B=- B=_/tr B!|acde,acdetr
A%adb A! B=pq/rt A%cb A! A%beca A! B!|adb,cb,beca,becapqrt
A=bd A! B%pst B%ptqr B!|bd,bdptqr
A=abce A! A=dc m@7 n@5 A!|abce,abcem,abcemn,dcmn
A=de A! B=qs/_ A=abce A! n@5 B!|de,abce,abcen,abcenqs
A=eac A! B=- n@2 A=aebcd A! n@1 B=stp B! A=bc A! m@-|eac,eanc,anebcd,anebcd,anebcdstp,nbcstp,nbcstp
A=acde A! B=pqst m@0 A=ade B! A!|acde,macde,macdepqst,madepqst
A=edba A! m@1 A=aecd B=srtq A! m@2 B! n@- B=qpts B!|edba,emdba,maecd,aemcd,aemcdsrtq,aemcdsrtq,aemcdqpts
A%eadb A! A%ace B%sqr n@- B%qtrp B! m@7 B%pqst B! A!|eadb,eadb,eadbqtrp,eadbqtrmp,eadbpqsmt,acepqsmt
A=abcde A! A=ebc B?pqr b> n@1 n@8 B! A!|abcde,acde,ancde,acden,acden,enbc
A%bcdea A! A%ceda A! B=prst m@8 A%bdc m@7 B! A!|bcdea,ceda,cedam,cedam,cedamprst,bdcmprst
A%abcd A! A%abc n@7 b> B%qr m@7 B! m@7 n@5 A%dace A!|abcd,abcdn,acdn,acdnm,acdnmqr,acdnqrm,acdqrnm,dceqrnm
A=cde A! m@5 A=abcde A! B=pqs n@6 m@7 B!|cde,cdem,abcdem,abcdemn,abcdenm,abcdenmpqs
A=bde A! B=t/rpsq m@7 B! m@- B=t/_ B!|bde,bdem,bdemtrpsq,bdetrpsq,bdet
A%cea A! m@3 B=rtsq B! B=rt B! B=rqt B! B=qst B!|cea,ceam,ceamrtsq,ceamrt,ceamrqt,ceamqst
A=abcde A! B%pqst A=acde A=abde n@- m@4 A! B!|abcde,abcde,abcdme,abdme,abdmepqst
A=bd A! B?rqp B! A=bcea m@5 n@1 n@5 A!|bd,bd,bdm,bndm,bdmn,bmncea
A=ad A! A=bc A=bce B=pqst m@4 A=edc n@- A=cde A=bcad B! A!|ad,adm,adm,admpqst,bcadmpqst
A=bcd A! A=ebda A! A=abcde d@8 A!|bcd,ebda,ebad,abcde
A%b A! m@8 A%dcbae B%rpstq B! A%ade B%tr A%edc m@- n@- B! A!|b,bm,bmrpstq,brpstq,brpstq,btr,etrdc
A=bcad A! n@8 B=qr/_ B!|bcad,bcadn,bcadnqr
A=aebd A! A=edb A! A=abde m@5 B=t m@- A! B!|aebd,edb,edbm,edb,abde,abdet
A=b A! A=bac B%pqts A! B! m@- A=cab A! n@2|b,bac,bacpqts,bacpqts,cpqtsab,cpnqtsab
A=abc A! B=pqrt/_ B=pqr/st n@- B! A=aecd B=p/qst B! m@4 A!|abc,abc,abcpqrst,abcpqst,abcpmqst,aecpmqstd
A%bce A! A%deb n@8 B=pqrs/_ A! A%debac A! B!|bce,bcen,debn,debnac,debnacpqrs
A%dc A! A%ce n@8 A! B=pqrt B! n@2 B~|dc,dcn,cen,cenpqrt,cenpqrt,cen
A=bc A! A=bcde n@3 m@- m@6 A=abcde m@2 B=qrst B! A!|bc,bcn,bcn,bcnm,bcmn,bcmnqrst,abcmnqrstde
A=ead A! A=cde B=_/pqst B! B=q/rs m@5 B=prst/_ B! A!|ead,eadpqst,eadpqmst,eadmprst,cdmprste
A=bad A! A=dc B=qst m@4 A! B!|bad,badm,dmc,dmcqst
A=cae A! n@5 A=acbd B=pqrs B! A! m@3 n@-|cae,caen,caenpqrs,anpqrscbd,anpmqrscbd,apmqrscbd
A=cead A! A=ae a@2 A!|cead,cead,ae
A=abde A! B=qt n@4 A=abc A! A=debc B! A!|abde,abden,abnc,abncqt,debncqt
A%abce A! B=pqt A%abcd m@- B=rst A! B!|abce,abce,abcd,abcdrst
A%ebac A! n@- A%bce B=- A! B!|ebac,ebac,bce,bce
A=dea A! A=bedc B=rq/p m@1 m@3 B! A!|dea,dmea,deam,deamrqp,bemrqpdc
A=daec A! B=spr B! B=- A=acb A! B!|daec,daecspr,acsprb,acb
A=bdce A! m@6 A=abced d@2 n@- A!|bdce,bdcem,bcdem,bcdem,abcemd
A=eadbc A! A=cde A! A=acb A=deb m@5 A!|eadbc,cde,cdem,demb
A=dbc A! m@2 A=cab A! n@8 A=ecdab A!|dbc,dbmc,mcab,mcabn,mecdabn
A=edca A! B=spqrt B=- n@3 n@8 A=cde B! B=rsp A=ad n@- B=pqrt A! B!|edca,edcna,edcan,edcan,edca,ad,adpqrt
A=eda A! A=cdbae n@3 B=_/prs B! B=_/tqs B=p/qr B! m@7 A!|eda,edan,edanprs,edanqrp,edanqrpm,cdbanqrpme
A=bced A! m@- m@- B%pst B! B%rt m@8 n@- A=abce A! B!|bced,bced,bced,bcedpst,bcedpstm,bcedpstm,abcepstm,abcertm
A=bed A! B=rq/_ B! A=deba A! n@0 n@- B=s/ptr A=ca A! B!|bed,bedrq,drqeba,ndrqeba,drqeba,rqca,casptr
A=e A! B=_/pst B! m@- A=bdcea B~ A!|e,epst,epst,e,bdcea
A=dbc A! A=cd B=pq/rs A! n@8 m@2 B=- A=ce m@- A! B=_/qr B!|dbc,cd,cdn,cdmn,cdn,cne,cneqr
A=cdeb A! A=abcde A! A=eadc A=bcde A! m@- n@5 A=adb A!|cdeb,abcde,bcde,bcde,bcden,adnb
A=ade A! A=aecdb A! A=cabe A!|ade,aecdb,cabe
A=bda A! m@7 n@- A=abcde B=prt B! A!|bda,bdam,bdam,bdamprt,amprtbcde
A=be A! n@7 B%pqt B! B%pqst B! n@2 B%qps n@1 B!|be,ben,benpqt,benpqst,benpqst,bnepqst,bneqps
A=bcde A! B%sqr B! A=ecbda B%pt A! B!|bcde,bcdesqr,esqrcbda,eptcbda
A=ebd A! A=bde n@1 A! m@6 A=cbad n@6 m@2 B=_/qrst b@0 B! A!|ebd,enbd,nbde,nbdem,bdemn,bdmen,bdmen,bdmenqrst,cbadmnqrst
A=cda A! A=ceda B=prst/_ A=cdaeb B! c@7 B=pq/rs B~ A!|cda,cdaprst,daprstc,dac,daceb
A=ab A! B=pq/tr A=ad m@6 n@- A! B!|ab,abm,abm,amd,amdpqtr
A=abde A! B%tr n@4 A=acde n@6 A! A=ad B! A!|abde,abden,abden,acden,acdentr,adntr
A=ca A! A=ced m@4 A=bdac A! B=pt B!|ca,cam,bdamc,bdamcpt
A%abce A! n@- B=- n@5 B=tsqp B! B=qrs B!|abce,abce,abcen,abcentsqp,abcenqrs
A=acde A! B=_/tsr m@4 A=acd n@6 B! m@3 A! A=ae A!|acde,acdem,acdemn,acdemntsr,acdmentsr,acdmntsr,amntsre
A=bce A! B%s A=abe A! B!|bce,abe,abes
A=abe A! B=qspr A=eadc n@5 A! B=rst m@8 m@- B!|abe,aben,enadc,enadcm,enadc,enadcrst
A%acd A! B%sptq B! m@- m@1 n@0|acd,acdsptq,acdsptq,amcdsptq,namcdsptq
A=abc A! B=rts A=adeb n@3 B! B=ptr m@1 B! A!|abc,abcn,abcnrts,ambcnrts,ambcnptr,amdebnptr
A%a A! B=rst/q B! n@- B~|a,arstq,arstq,a
A=eac A! n@8 m@1|eac,eacn,emacn
A=ea A! B=r A=ace A! B=prt A=be B! A!|ea,ace,aceprt,beprt
A=dce A! m@2 B=ts n@8 B! B=rptq m@4 B!|dce,dcme,dcmen,dcments,dcenmts,dcenmrptq
A=ace A! A=deca n@5 A! A=bdae n@- A!|ace,acen,denca,deca,bdae
A=cabd A! B=- B! m@4 A=d A!|cabd,cabd,cabdm,dm
A=ce A! B=rspqt B! A=abcde m@0 c> B=pqrt B=pqr B=sp B! A=cbea A!|ce,cerspqt,mcerspqt,merspqt,mesp,mbespa
A%dceab A! A%acde n@8 e@2 B?sqr A! B!|dceab,dceabn,dceabn,acden,acden
A=abcde A! B%qtpr B! A=abc A!|abcde,abcdeqtpr,abcqtpr
A=abc A! A=abcde B?r A=abde n@7 B! B=- B=rt n@4 B! A!|abc,abcn,abcn,abcn,abcnrt,abnrtde
A=caeb A! A=dac B%q B! A=abd B%prst A! B!|caeb,caebq,abqd,abpdrst
A%cdab A! n@2 m@3 A%deb A!|cdab,cdnab,cdnmab,denmb
A=bce A! n@- B=pqrst/_ B=p/qrst B! m@- m@5 n@-|bce,bce,bcepqrst,bcepqrst,bcepqmrst,bcepqmrst
A=ecda A! n@0 m@- A=cabe m@4 m@1 A!|ecda,necda,necda,necdma,nmecda,nmcabe
A=abde A! A=ebcd m@2 b@0 B=tp B! m@2 B~ A! A=ecbad A!|abde,abmde,bamde,bamdetp,bamdetp,bamde,mebcd,mecbad
A%adeb A! m@5 B%pqrs B%ptr B!|adeb,adebm,adebmptr
A%abce A! B=qst B! B~ m@- A%edab a> A!|abce,abceqst,abce,abce,bce,dab
A=acde A! B=prt n@8 A=cdb n@2 B! A!|acde,acden,acnde,acndeprt,cndprtb
A%ebcda A! A%dbc d@4 n@2 B=qrt m@5 m@5 B! A!|ebcda,ebcad,ebncad,ebncamd,ebncamd,ebncamdqrt,dbncmqrt
A=aec A! B=pst m@1 B! B=psrtq B!|aec,amec,amecpst,amecpsrtq
A%d A! A%cbde n@8 B=pqr/s B! n@2 A%abcd n@4 B=r/qsp m@7 n@5 A! B!|d,dn,dnpqrs,dpnqrs,dpqrns,dpqrnsm,dpqrsnm,apqrsnmbcd,arqsnmbcdp
A%abcd A! A%abcde A! B=p/qrs B! n@2 B=tq/pr B!|abcd,abcde,abcdepqrs,abncdepqrs,abncdeprtq
A%ab A! A%deca B=- A%abcd B! A!|ab,ab,abcd
A=abcd A! m@3 B%rts A=bde d> B%sqpr B! A!|abcd,abcmd,abcm,abcmsqpr,bmsqpre
A=de A! B%r B%qrst B! B%pqst A=ade B! A!|de,deqrst,depqst,adepqst
A=ecda A! A=cdabe B=_/rqsp A! A=acd B=pq/rt B! n@- A!|ecda,cdabe,cdabepqrt,cdabepqrt,apqrtcd
A=cde A! B?pqt n@2 A=ab n@2 n@0 A! m@- B!|cde,cdne,cdne,ncde,nab,nab,nab
A=abc A! A=abc B%srpq n@1 A! B!|abc,anbc,anbc,anbcsrpq
A=be A! B=stqr B! A=cedba B=pqrst A! m@4 m@3 n@0 B~|be,bestqr,cestqrdba,cestmqrdba,cesmtqrdba,ncesmtqrdba,ncemdba
A=cde A! B=qr B=pqt B! A=ace m@6 A!|cde,cdepqt,cdepqtm,acepqtm
A%ade A! B=pqs/_ B! B=qr/s n@2 B!|ade,adepqs,adnepqs,adneqrs
A%bcda A! B%prs B! B~ A%cbed m@8 n@- c> m@0 A!|bcda,bcdaprs,bcda,bcdam,bcdam,bdam,mbda,mced
A=abcde A! m@3 n@8 B=_/rtsp B!|abcde,abcmde,abcmden,abcmdenrtsp
A%ade A! m@1 n@0 A%abde A!|ade,amde,namde,nambde
A=a A! m@2 A=abce A=db B%stpq A! B!|a,am,mdb,mdbstpq
A=cd A! n@1 A=aceb A! m@6 A=dea n@7 m@5 A!|cd,cnd,acneb,acnebm,acebmn,acebnm,denma
A=abde A! B=pqrst m@- A=abce A=abce B! m@1 A! A=ad A!|abde,abde,abdepqrst,ambdepqrst,ambcepqrst,ampqrstd
A=bcde A! B=sr/t A=bde A=ade A! B!|bcde,ade,adesrt
A=cab A! A=cde n@0 A=abcde B=prst n@8 A=bae A! A=bde n@4 B! A!|cab,ncab,cabn,bnae,baen,baenprst,bdenprst
A=dce A! A=ebcda A=dace B%pst B! A!|dce,dcepst,dacepst
A=acbe A! n@6 B=- n@0 B=p/t A=cba B! A=abce n@- B=pqr/st B=tp/q B! A!|acbe,acben,nacbe,nacbept,acbept,acbetpq,abcetpq
A=abcde A! B=- B! A=beca B~ n@7 A!|abcde,abcde,abcde,abcden,benca
A=cbeda A! n@1 B=rqst n@5 B!|cbeda,cnbeda,cbedan,cbedanrqst
A=abcde A! m@1 A=be B=pqs A=abde B=pqrst B! B=_ A! B!|abcde,ambcde,ambcdepqrst,ambdepqrst,ambde
A=aedb A! m@7 B=pt n@7 B! B=qr m@2 A=ade A! n@5 B!|aedb,aedbm,aedbmn,aedbmnpt,aemdbnpt,amdnpte,amdptne,amdneqr
A=eba A! B=- m@7 B! B=sq/tp B! B?s B!|eba,ebam,ebam,ebamsqtp,ebam
A=ace A! n@7 m@5|ace,acen,acenm
A=dca A! B%psqr B! A=dba B%pt A! B%p A=acde B! A!|dca,dcapsqr,dbapsqr,dbap,apcde
A=bde A! n@8 n@3 m@4|bde,bden,bden,bdenm
A=acde A! B=prqs/t B! n@5 n@6 m@8 A=de B=qts/_ B! A!|acde,acdeprqst,acdepnrqst,acdeprnqst,acdeprnqmst,acdenqmts,denqmts
A=abcde A! n@6 A=abcde A=ade n@0 n@2 d@8 A! B=ts n@5 A=decb B! A!|abcde,abcden,nabcde,abncde,abnced,aned,aedn,aednts,edntscb
A%abce A! B%pqrst B! m@2|abce,abcepqrst,abmcepqrst
A=acde A! m@0 m@- B=_/tpq A=cab m@6 A=bed B! A!|acde,macde,acde,acdem,acdemtpq,bemtpqd
A%abcd A! m@0|abcd,mabcd
A=abcd A! m@2 B%rs A=abce A! B!|abcd,abmcd,abmce,abmcers
A=bcdae A! m@2 n@- n@5 B=ps B=qtp B!|bcdae,bcmdae,bcmdae,bcmdane,bcmdaneqtp
A=bce A! A=abcde A=ae A! n@1|bce,ae,ane
A=ebdc A! A=bd n@5 B%pst A! B! B%pqrst A=abec d@8 B! A!|ebdc,ebdcn,bdn,bdnpst,bnpstd,bnpqrdst,abnpqrstec
A%ed A! A%bde B=_/qs B=p/sr B! A!|ed,edpsr,bdpsre
A=bedc A! A=acd B=pst A! B=pqst A=abce A! B!|bedc,acd,abce,abcepqst
A=abc A! n@2 m@3 B=rt A=abce a@3 m@- B! A!|abc,abnc,abnmc,bnmac,bnac,bnacrt,bnacrte
A%abcde A! A%ebdc B=rtsq m@3 n@4 m@4 n@4 m@3 n@3 n@1 A%abde A! B!|abcde,abcmde,abcmnde,abcnmde,abcmnde,abcmnde,abcnmde,anbcmde,anbdme,anbdmertsq
A=ce A! m@8 A=cea A! n@7 B=tsrq B!|ce,cem,cema,ceman,cemantsrq
A%ceb A! n@4 A%abcde m@- m@5 A%becd m@3 A!|ceb,cebn,cebn,cebnm,cebmn,becmnd
A=abcde A! m@8 A=adcb B=_/ps m@- B! A! A=eabc m@5 A!|abcde,abcdem,abcde,abcdeps,adpscb,adpscmb,eapsmbc
A=edca A! B=tqr B! m@7 A=abce B=qt B! B=st B! B=qst A! B!|edca,edcatqr,edcatqrm,edcaqmt,edcamst,amstbce,amqstbce
A=eacd A! B=_/srqtp m@7 B! B=- n@6 A=abcde A! B!|eacd,eacdm,eacdmsrqtp,eacdmsnrqtp,abcdmsnrqtpe,abcdmne
A%dabc A! B=pqrst B! A%abde m@- B~ n@6 m@5 n@7 A!|dabc,dabcpqrst,dabcpqrst,dabc,dabcn,dabcnm,dabcmn,abdemn
A%bcde A! m@6 A%abcde m@2 B=pqs A! n@- A%abcd B=pqtr B! A!|bcde,bcdem,bcmde,abmcde,abmcde,abmcdepqtr,abmcdpqtr
A=ecda A! n@3 A=ea m@2 A!|ecda,ecdna,ecmdna,emna
A=bca A! n@3 m@5 m@5 B%prst m@5 A=abde A! B!|bca,bcan,bcanm,bcanm,bcanm,anmbde,anmbdeprst
A=ba A! m@- A=aedc m@2 n@1 B%ps B! A!|ba,ba,bam,bnam,bnamps,nampsedc
A=_ A! A=bc A! n@- B=s m@- B!|_,bc,bc,bc,bcs
A=bce A! A=abcde B%prst n@4 A! A=e A! B!|bce,bcen,abcden,en,enprst
A=ce A! A=bcde A! B%tqs B%tp B%prs B!|ce,bcde,bcdeprs
A%ab A! A%dceb B=pqrs A%abc A%cba B! n@7 A!|ab,abpqrs,abpqrsn,cbpqrsna
A=eb A! A=acbe n@7 m@0 m@3 A=bdeac B=pst A! B!|eb,ebn,mebn,ebnm,bnmdeac,bnmdeacpst
A=cdabe A! n@5 A=abde n@- A! A=cba A=bcde A!|cdabe,cdaben,cdabe,abde,bcde
A%cde A! A%ad B=- A! B!|cde,ad,ad
A=abcd A! A=abcde B=rpt/_ n@- A! B!|abcd,abcd,abcde,abcderpt
A=abcde A! A=bdeac A=acd A! B?rtqp B!|abcde,acd,acd
A=abcde A! B=pr m@4 A=dcbae B! A!|abcde,abcdme,abcdmepr,dmcbaepr
A%bade A! B=prs A%abcde n@- B! n@2 B~ a> A!|bade,bade,badeprs,bandeprs,bande,bnde,ancde
A=eadc A! n@6 B?pst B! B?p A=a n@1 B! n@5 A!|eadc,eadcn,eadcn,enadc,enadc,eadcn,an
A%bd A! m@- A%ed A%dba m@1 B=pqs/t m@7 A! B!|bd,bd,bmd,bdm,dbma,dbmapqst
A%bcde A! B=q n@3 A%ade B! n@- B=st A! B!|bcde,bcdne,bcdneq,bcdeq,adeq,adest
A=bdae A! n@3 A=c A=adeb B=prst B! A!|bdae,bdane,bdaneprst,andeprstb
A=abc A! B=s B! A=aedcb A=ecda A!|abc,abcs,ecsda
A%cab A! m@3 A%abde c> n@0 B%qrs B! A!|cab,cabm,abm,nabm,nabmqrs,nbdmqrse
A=abcde A! m@8 n@3 m@1 m@1 n@7 A=abc B=ps/t B! A!|abcde,abcdem,abcndem,ambcnde,ambcnde,ambcden,ambcdenpst,ambcnpst
A=abde A! A=abcde n@2 n@0 B=t/qrs A=ace A! B=_/pqrs B!|abde,abnde,nabde,nace,nacepqrs
A=abe A! B=tpr/_ B! B=s/rq B!|abe,abetpr,abesrq
A=ca A! B%rpstq A=dacbe B%ptq A! B! B%srq B! A=bde A!|ca,dacbe,dacbeptq,dacbesrq,bdesrq
A%eac A! A%ae A! A%abcde e@0 n@2 A!|eac,ae,ea,ean,bancde
A=ade A! B%qsp m@3 A=cdab A! B%pqrs B!|ade,adem,cdmab,cdmabpqrs
A%c A! B=qs A%abde A! m@- B!|c,abde,abde,abdeqs
A%acde A! A%ebd A! n@5 B=trq m@- A%bcde n@6 A! A%dea A! B!|acde,ebd,ebdn,ebdn,ebdn,bcdne,dean,deantrq
A=de A! B=- A=da B! B=qst B! A!|de,de,deqst,dqsta
A=ace A! n@- B=_/pq B=tq/r B! B=p/t m@8 B=_/tp B!|ace,ace,acetqr,acetqrm,acemtp
A=aecdb A! B=- B! B=pqt A=cae n@4 A=dcae A! B=pqrst B!|aecdb,aecdb,aecdnb,dncae,dncaepqrst
A%ecbd A! A%ea n@6 m@0 A%cad B%srtp m@7 n@8 A! B!|ecbd,ecbdn,mecbdn,ecbdnm,ecbdmn,cadmn,cadmnsrtp
A=cbd A! A=ed A! A=edac B=rq A! B!|cbd,ed,edac,edacrq
A=abcd A! A=ace A! B=st/p A=abe B=pqr/st A! A=ade m@7 m@2 B! A!|abcd,ace,abe,abem,abme,abmepqrst,amdepqrst
A=bde A! B%rqpt A=dec A! n@0 A=edba B! n@- A!|bde,dec,ndec,ndecrqpt,decrqpt,erqptdba
A=bcea A! m@3 A=a m@1 A! B%ts B!|bcea,bcema,bmcea,ma,mats
A%abcd A! B=pqrt m@- m@0 m@8 n@5 m@3 A%abde B! n@8 n@7 m@7 A!|abcd,abcd,mabcd,abcdm,abcdmn,abcmdn,abcmdnpqrt,abcmdpqrnt,abcmdpqnrt,abcdpqnmrt,abdepqnmrt
A=dc A! m@0 B=rs B=rst B!|dc,mdc,mdcrst
A%de A! B=stqr m@- B! A%dbce n@2 A%abce d@4 n@0 m@7 A!|de,de,destqr,denstqr,enstdqr,nestdqr,nestdqrm,nbstaqrmce
A=abce A! n@2 n@5 A=bde m@0 A!|abce,abnce,abcen,mabcen,mbden
A=edb A! m@6 B%pqt A=abec B! A!|edb,edbm,edbmpqt,abmpqtec
A=c A! B%rst m@- B%pqrs A=abcd n@4 A! B!|c,c,cn,abcnd,abcndpqrs
A=bde A! A=abcde B%rst B%pqrst A! B%qt B%trs m@8 B%pqrs n@6 B!|bde,abcde,abcdem,abcdemn,abcdemnpqrs
A=cde A! B=- A=bc B=_/sr n@0 A! B=pq/rst n@3 B!|cde,ncde,nbc,bcn,bcnpqrst
A%bd A! A%cbea A! m@- B%rst B! m@6 B%qrt B! n@7 B%rqt B!|bd,cbea,cbea,cbearst,cbearsmt,cbeaqrmt,cbeaqrmnt,cbearqmnt
A=cdbe A! A=adbe A! B=r/qt A=aebd A! B!|cdbe,adbe,aebd,aebdrqt
A%abcde A! A%abcde n@5 m@0 A!|abcde,abcden,mabcden,mabcden
A=bda A! B=qrs m@6 n@5 A=acde A! A=beac B! A=abcde A=adbe A!|bda,bdam,bdamn,amncde,amncdeqrs,amndbeqrs
A%ca A! n@8 A%abce A! B=pqs/t B!|ca,can,abnce,abncepqst
A=abd A! m@3 A=bce A! B=_/pqs B! n@8 A=bcea A! B=pqrs/t n@8 B!|abd,abdm,bmce,bmcepqs,bmcepqsn,bmcepqsna,bmcepqsan,bmceanpqrst
A=abcde A! m@- A=abcde B=qsr a@5 A! B!|abcde,abcde,bcdea,bcdea,bcdeaqsr
A=da A! n@- B=pqst B! n@3 B~|da,da,dapqst,dapnqst,dan
A%abc A! m@- B?pst m@- B! B?pqrst n@6 B!|abc,abc,abc,abc,abcn,abcn
A=dbce A! A=edab A! B=qr B!|dbce,edab,edabqr
A%abcd A! B=pq/t m@8 m@1 n@7 A%bcde B! A!|abcd,abcdm,ambcd,ambcdn,ambcdnpqt,bmcdenpqt
A=caeb A! m@1 A=abcd B%pqrst B! A!|caeb,cmaeb,cmaebpqrst,mabpqrstcd
A=ecad A! B=_/pqrs n@7 A=abcde B! B=_/qsr m@5 A! B!|ecad,ecadn,ecadnpqrs,ecadnmpqrs,abcdnmpqrse,abcdnmqser
A=bcda A! B=qs B! m@- B=pqts B! B~ A=ace A=abd A!|bcda,bcdaqs,bcdaqs,bcdapqts,bcda,abd
A=abc A! A=acd A! A=ebdc A! A=ceab A=abcde A!|abc,acd,ebdc,abcde
A=cdab A! n@8 A=cbed n@5 m@0 m@1 B%qp m@8 m@3 A=cde A! B!|cdab,cdabn,cdabn,mcdabn,cmdabn,cdabnm,cdambn,cdmne,cdmneqp
A=abde A! B?qrspt A=abcde A=abd B! A!|abde,abde,abd
A=bcde A! B=_ A=abcde B! B~ n@5 A!|bcde,bcde,bcde,bcden,abcden
A=acde A! A=bde d@4 n@1 B=- A=bcd B! B=pqst A=aed A! B!|acde,aced,anced,anced,aned,anedpqst
A=dc A! A=abcde A=abcde A=abcde B=q/rts A! B!|dc,abcde,abcdeqrts
A=dbc A! m@4 B%pqst m@2 A=a B! B%pqs n@7 A! B!|dbc,dbcm,dbmc,dbmcpqst,dbmcpqsnt,mpqsnta,mpqsna
A%abcde A! A%abcde A%abde B=pqrst B=prq B! B=- e@6 A! B!|abcde,abcdeprq,abcdpreq,abdeprq,abde
A=b A! m@- A=bce n@8 B=pr n@5 B=rsqt B=pts m@3 A! B!|b,b,bn,bn,bnm,bnmce,bnmcepts
A=abcde A! n@8 A=ca m@7 A=abcde A! B=qr A=baed n@2 B=qt B! A!|abcde,abcden,abcdenm,abcdenm,abncdem,abncdemqt,bnaemqtd
A=ace A! n@6 B=pqs B! B=pqs B! A=bde A=abcde B=rq a> A! B!|ace,acen,acenpqs,acenpqs,cenpqs,bcdenpqs,bcdenrq
A=d A! m@1 A=deca A=abd B?rst m@4 m@6 m@- A! B!|d,dm,dm,dm,d,abd,abd
A=a A! A=abdc B=sqpt B! A! B~ m@- A=bac m@1 A!|a,asqpt,asqptbdc,abdc,abdc,ambdc,mbac
A%bde A! n@- A%abce B%rqps A%bc B! A!|bde,bde,bderqps,bcrqps
A=abcde A! A=abc B?sr A! n@3 m@7 A=acde A=acde B! A!|abcde,abc,abcn,abcnm,abcnm,acnmde
A=dcab A! A=ac c@5 B=sqp B! B=ps B! B=rps n@- n@2 A! n@- B!|dcab,dabc,dabcsqp,dabcps,dabcps,danbcps,anpsc,apsc,arpsc
A=cdab A! B%prt m@1 A=b A! m@4 m@6 A=ace B! A!|cdab,cmdab,mb,bm,bm,bmprt,mprtace
A=abcd A! A=bcde A! m@0 B%qst B!|abcd,bcde,mbcde,mbcdeqst
A=dbeac A! m@4 n@2 n@3 A=abce A!|dbeac,dbeamc,dbneamc,dbenamc,nambce
A=bcd A! A=ade B%pqrt m@3 A! B!|bcd,bcdm,adme,admepqrt
A=acde A! A=cde a@0 m@8 B=pqst n@8 B! B~ m@- n@- m@- A!|acde,acde,acdem,acdemn,acdemnpqst,acdemn,acden,acde,acde,cde
A=_ A! m@1 B=rptqs B! n@8|_,m,mrptqs,mrptqsn
A=acbe A! n@8 B=- A=abcde B! A! n@5 A=c B~ d@8 A!|acbe,acben,acben,abcden,abcden,abcden,abcend,cn
A=acde A! B=prt B! B=pqrs B!|acde,acdeprt,acdepqrs
A%edb A! A%aeb A! B=pqrt B!|edb,aeb,aebpqrt
A=abcde A! A=cedb n@4 A! m@2 B=trps m@0 m@8 B!|abcde,abcdne,cnedb,cnmedb,mcnedb,cnedbm,cnedbmtrps
A=bde A! A=acde m@3 B%q A! m@7 A=acd B! A!|bde,bdem,acdem,acdem,acdemq,acdmq
A%baec A! B=rq B=prs B=rqts B=p B!|baec,baecp
A=cdbea A! m@0 B=rsqtp/_ B=r/pts A=be B! e@2 A! m@5|cdbea,mcdbea,mcdbearpts,mcedbarpts,mebrpts,ebrptms
A=abcde A! m@4 m@3 m@5|abcde,abcdme,abcmde,abcdem
A=abcde A! B%pqrt B! n@7 B?prs B!|abcde,abcdepqrt,abcdepqnrt,abcden
A=abcd A! A=acde A=ab m@- A! A=cadb B=pqrt A! B! A=ab A!|abcd,abcd,ab,cadb,cadbpqrt,abpqrt
A%cde A! B=pqrs m@8 B!|cde,cdem,cdempqrs
A=ace A! B=qptsr B! A=abe n@- n@- A=acde n@3 B=pqrs A! B!|ace,aceqptsr,aceqptsr,aceqptsr,acenqptsr,acdenqptsr,acdenpqrs
A=ceb A! B=rst n@4 n@- B! A=ed B=str B! A=abcde A=_ A!|ceb,cebn,ceb,cebrst,cebstr,str
A=ea A! A=abe e@0 B=pq/_ A! A=dcb A! B!|ea,ea,abe,dcb,dcbpq
A=bce A! B=pqst m@4 A=bca B=q B! n@0 m@3 B=pst B! A!|bce,bcem,bcemq,nbcemq,nbcmeq,nbcmepst,nbcmpsta
A=debac A! n@7 n@6 A=ecb B=p/rst n@0 a@6 A! B!|debac,debacn,debacn,ndebac,ndebca,necb,necbprst
A=acde A! m@0 n@3 A=cedb A=aeb A! A=abd n@8 B=spq A=a m@- A! B!|acde,macde,macnde,maneb,maebn,aebn,an,anspq
A%ebcda A! A%acd A! A%bde n@- n@1 A!|ebcda,acd,acd,ancd,bnde
A=d A! B=qst A=dbea m@0 A! B! B=prt B! B=- B!|d,md,mdbea,mdbeaqst,mdbeaprt,mdbea
A%bce A! m@- A%acd A! B=tpqr A%bd A! B!|bce,bce,acd,bd,bdtpqr
A%deb A! B=pq/t B=_/qr n@- B! A%ace B=psqt/r A! B!|deb,deb,debqr,aceqr,acerpsqt
A=dce A! B=_/pqs B! B=s/tr B~ A=acde A!|dce,dcepqs,dce,acde
A=de A! A=aceb B%pqrt m@- A=abcde B! n@3 A=cde m@0 n@1 B~ n@3 A!|de,de,depqrt,depnqrt,mdepnqrt,mndepqrt,mnde,mden,mcden
A=abc A! B%qst B! A=cde B?pqs n@- m@- B! B%prt B~ A!|abc,abcqst,abcqst,abcqst,abc,abc,cde
A=edb A! A=ebad m@- m@3 m@- B%pst A! B!|edb,edb,edbm,edb,ebad,ebadpst
A%abc A! A%eadc A%abcde n@8 m@- B=prtqs A! B!|abc,abcn,abcn,abcnde,abcndeprtqs
A%deca A! A%ced A! B=_/pqrs B!|deca,ced,cedpqrs
A=bde A! n@8 A=abde e@0 A! n@- B%rst B%pqr B!|bde,bden,ebdn,eabdn,eabd,eabdpqr
A=edbc A! A=b n@- A! n@- A=abce A! B=qs m@0 A=dbc B! A!|edbc,edbc,b,b,abce,mabce,mabceqs,mdbcqs
A=abcde A! B=t n@5 A=abe m@6 m@8 A=acde B=rptq n@2 B! A!|abcde,abcden,abcdenm,abcdenm,abncdem,abncdemrptq,ancdemrptq
A=abcde A! B%prst A=bcde n@0 B! A!|abcde,nabcde,nabcdeprst,nbcdeprst
A=abcde A! B%t B! B%pt B!|abcde,abcdet,abcdept
A=abe A! B=pst A=abcd B! B=pqrst B! A!|abe,abepst,abepqrst,abpqrstcd
A=abcd A! B=t B=stq m@- A=bc A! B! m@0 m@5|abcd,abcd,bc,bcstq,mbcstq,bcstqm
A=abcd A! A=bce m@7 B=p/srq A=cbe m@- A! A=abcd B=r/q n@2 B! A!|abcd,abcdm,abcd,cbe,cbne,cbnerq,abnrqcd
A=ace A! B=_ m@7 A=bacd c> A! B!|ace,acem,aem,bamd,bamd
A=eb A! A=cde n@1 n@7 A=cedb A!|eb,enb,ebn,cedbn
A=bcd A! A=dceab B%pqt B! m@4 m@2 A! B%pst A=dcb A=abde A=bd m@6 B! A!|bcd,bcdpqt,bcdpmqt,bcmdpqt,mdpqtceab,dpqtcemab,dpstcemab,pstmbd
A=abe A! m@7 n@4 B=_/ps B! A=abe A!|abe,abem,abemn,abemnps,abemnps
A%abce A! A%ed A! B=sq A%ec B! B=rp B! A! B=pqrts A%bce B! A!|abce,ed,edsq,edrp,ecrp,ecpqrts,bcpqrtse
A%cd A! A%a B%sqrt B! A! m@1|cd,cdsqrt,asqrt,amsqrt
A=abcde A! m@5 A=ae m@- A! B%prs B!|abcde,abcdem,abcde,ae,aeprs
A=abde A! B%tprs A=ae B! m@2 n@2 n@1 B~ A!|abde,abdetprs,abmdetprs,abnmdetprs,anbmdetprs,anbmde,anme
A=bce A! B=qrs A=deca B=rp m@5 A=aebc B! A!|bce,bcem,bcemrp,aemrpbc
A%abce A! A%dcab B=pqrst n@4 B! B=qtsp A! B!|abce,abcen,abcenpqrst,dcabnpqrst,dcabnqtsp
A=cabd A! B=pqst B! A=abce A!|cabd,cabdpqst,abpqstce
A=abcd A! B=rpt n@4 n@8 m@3 A=cba d@6 a> B! A!|abcd,abcdn,abcdn,abcmdn,abcmnd,bcmnd,bcmndrpt,cmnrptba
A=acd A! A=de B=sptrq B! A! B=pqt A=bcd B! A!|acd,acdsptrq,dsptrqe,dpqet,bcdpqt
A=abe A! B=_/ps B=pqs/_ B!|abe,abepqs
A=dae A! B=ts B! m@3 m@6 A=ea B=qt m@3 m@6 n@- A! B!|dae,daets,daemts,daetsm,daemts,daetsm,daetsm,etsma,eqtma
A=ecda A! A=abe n@- B=pqst/_ B! A!|ecda,ecda,ecdapqst,apqstbe
A%dcba A! A%bcad m@- n@5 m@1 A%cdeb B=rqs A! B!|dcba,dcba,dcban,dmcban,cmdebn,cmdebnrqs
A=eadcb A! B=qr B! B~|eadcb,eadcbqr,eadcb
A=ace A! m@7 A=e m@- B%stp A=acbe A=acd B! B%pqrt A! B!|ace,acem,ace,acestp,acstpd,acpqrdt
A=ace A! A=bedc n@- A=abcd A! B=p/qst B!|ace,ace,abcd,abcdpqst
A=cde A! m@2 n@- m@- A=ce B=rs B! A!|cde,cdme,cdme,cde,cders,cers
A=cb A! A=ac A! A=de m@- m@5 A! B=pqt B! B=prs A=abcde A! B!|cb,ac,ac,acm,mde,mdepqt,mabcdepqt,mabcdeprs
A=b A! B=rtps A=cbd B! A!|b,brtps,cbrtpsd
A=ba A! n@- A=bc A=acde A!|ba,ba,acde
A=abe A! A=cbe B?qs A! m@2 B! n@- A=abde m@- A!|abe,cbe,cbme,cbme,cbme,cbe,abde
A=bad A! n@0 m@- B%pqrs n@8 A=dabec A=ca A! B!|bad,nbad,nbad,badn,can,canpqrs
A=dacb A! m@8 m@5 n@4 B?qrp A=abcd B! A! A=abde A!|dacb,dacbm,dacbm,dacbnm,dacbnm,abnmcd,abnmde
A=abcde A! m@3 n@5 A=aceb n@3 m@8 A! n@4 A=bce B=qspr A=abde B! A!|abcde,abcmde,abcmdne,abcnmde,abcndem,acnemb,acemnb,acemnbqspr,amnbqsprde
A%aecb A! B=r/sqpt n@5 A%becda A! m@7 A%ecdba A! B!|aecb,aecbn,becdna,becdnam,ecdbnam,ecdbnamrsqpt
A%eac A! n@- B=pqst/_ B! A%ac A!|eac,eac,eacpqst,acpqst
A=daec A! n@- B?qrst A=daebc A! B=qtsr m@0 B!|daec,daec,daebc,mdaebc,mdaebcqtsr
A=acde A! B=pqrst/_ n@3 B! n@1 B=- B! B=_/pqs B! A=ecd A!|acde,acdne,acdnepqrst,ancdepqrst,ancde,ancdepqs,nepqscd
A=cd A! m@- n@- A=becd n@7 A=bd m@8 A!|cd,cd,cd,cdn,cdnm,bdnm
A=bce A! m@4 A=acd B=pqs m@1 A! B!|bce,bcem,bmce,macd,macdpqs
A=acde A! m@5 A=abedc A=cd n@7 B%pqr B! m@3 B?pqrst A! B!|acde,acdem,acdemn,acdemnpqr,acdmenpqr,cdmnpqr,cdmn
A=_ A! n@4 n@2 B=sp B=prt A=bce A! B! m@8 B=sp B!|_,n,n,nbce,nbceprt,nbceprtm,nbcespm
A=abce A! B=rpq A=ae B! B=prs m@8 A! B! m@- B=srq B!|abce,abcerpq,abcerpqm,aerpqm,aepmrs,aeprs,aesrq
A=ec A! A=deba B=trq m@8 B! A!|ec,ecm,ecmtrq,demtrqba
A=abcd A! m@2 n@7 m@-|abcd,abmcd,abmcdn,abcdn
A%acb A! B=t B! B=tqs A%cad A! B!|acb,acbt,cadt,cadtqs
A=abced A! n@6 m@7|abced,abcedn,abcednm
A%abe A! B=rs A%bea A! n@5 A%bedca B! A!|abe,bea,bean,beanrs,bednrsca
A%abcde A! A%bcde m@5 A! m@- n@3 A%abcde B=_/prq B! A!|abcde,abcdem,bcdem,bcde,bcdne,bcdneprq,abcndprqe
A=acde A! A=abde A! n@6 m@4 A=abcde A!|acde,abde,abden,abdemn,abcdemn
A=e A! B%pqrs n@2 B! A=acd A!|e,en,enpqrs,npqrsacd
A=d A! B%rst B! A=ebd A! B%pqrt A=ebacd B%ptrq A=bcde B! A!|d,drst,ebdrst,ebdptrq,bcdptrqe
A=bce A! B=qpt n@8 B=pqrst A=dceb B! n@- b> A!|bce,bcen,bcenpqrst,bcepqrst,cepqrst,dcepqrstb
A=abde A! m@1 B=trs/p m@8 B! A=ba n@0 A!|abde,ambde,abdem,abdemtrsp,nabdemtrsp,nbmtrspa
A=eba A! A=abcd B=qtpr B! A! A=abcde B=qptrs A! A=dabce b> n@0 A! B!|eba,ebaqtpr,aqtprbcd,aqtprbcde,aqtprcde,naqtprcde,nqtprdabce,nqptrdabces
A=ade A! A=cb A! m@5 B%rs m@- m@- A=cb m@- n@6 m@3 B! A!|ade,cb,cbm,cb,cb,cb,cbn,cbnm,cbnmrs,cbnmrs
A=cd A! A=aeb n@7 n@8 n@3 B?prt n@0 A=ecd A! B!|cd,cdn,cdn,cdn,ncd,necd,necd
A=ca A! A=ac A=badc A=cbd B=qrs m@7 B! n@2 A! A=cabe A=cab A!|ca,cam,camqrs,canmqrs,cnmqrsbd,cnmqrsab
A%de A! B=tsrqp B! m@-|de,detsrqp,detsrqp
A=cda A! B=q/str m@- A=ad m@0 A! A=deacb A! n@- B!|cda,cda,mcda,mad,mdeacb,mdeacb,mdeacbqstr
A=abcde A! n@8 B=pt/r B! B=qs/tr B! B?strp B! B=r/st A=ceab B! A!|abcde,abcden,abcdenptr,abcdentrqs,abcden,abcdenrst,cenrstab
A=ade A! B=qrst A=ad B! a@0 m@2 A! A=ab A!|ade,adeqrst,adeqrst,admeqrst,admqrst,amqrstb
A=dbac A! A=bce A! m@6 m@3 B%pqrst B! A=bace A=ace B%qrps n@6 A! B!|dbac,bce,bcem,bcem,bcempqrst,bcempqnrst,acempqnrst,acemqrnps
A=bc A! A=edc B?qrt n@7 m@1 B=rpsqt A! A=ebad A! B!|bc,bcn,bmcn,medcn,mebadn,mebadnrpsqt
A=dbcea A! A=cedba b> n@0 B=qst A! B!|dbcea,dcea,ndcea,ncedba,ncedbaqst
A=dcae A! B=r/tsp B=q/ts m@6 B! m@7 B~ A=abcde A! A=ade e> A!|dcae,dcaem,dcaemqts,dcaeqtsm,dcaem,abcdem,abcdm,adm
A=bac A! B=pqrst n@0 A=abc A! B!|bac,nbac,nabc,nabcpqrst
A%abc A! B=_/ts m@7 B! B~ A%abde b@1 m@- n@- A!|abc,abcm,abcmts,abcm,abcm,abc,abc,abde
A%ebdca A! A%cbd n@4 A! m@8|ebdca,ebdcna,cbdn,cbdnm
A=abcde A! A=acde B=tq B! n@- A!|abcde,abcdetq,abcdetq,acdetq
A=cdae A! A=bde B=pq/rs B! A!|cdae,cdaepqrs,bdepqrs
A=cbde A! A=ebda n@- m@- B=pqrs B=sq B! A!|cbde,cbde,cbde,cbdesq,esqbda
A%bde A! B=qr A%abcd m@4 B! B=qptr A%abed B! A!|bde,bdem,bdemqr,bdemqptr,abemqptrd
A=bde A! B=_/prs B! m@- m@7 m@4|bde,bdeprs,bdeprs,bdeprsm,bdepmrs
A=abce A! B=_/rqpts m@- A=acde m@1 n@5 n@0 A! B!|abce,abce,ambce,ambcen,nambce,namcde,namcderqpts
A=abced A! B=qrtp A=bec n@- B! B?pq B! B=pqrt A=ae B! A!|abced,abced,abcedqrtp,abced,abcedpqrt,aepqrt
A%bcde A! B=s/r B! B?qst A%cebd d> A! B!|bcde,bcdesr,bcesr,cedsr,ced
A=abcde A! A=abcde A=abcde e@4 B=prt A=acde B! A!|abcde,abcde,abcdeprt,acdeprt
A=cabd A! A=abcd c@6 B?pqrst n@6 A! A=ae A! B!|cabd,abdc,abdcn,abcdn,ane,ane
A=abcde A! A=dbc n@1 B=- B=pqr B! A!|abcde,anbcde,anbcdepqr,ndpqrbc
A=dceb A! m@- A=bcde d> m@3 b@8 m@- A! n@8|dceb,dceb,ceb,cebm,cemb,ceb,bcde,bcden
A=abce A! A=bd B=tqsr B! A! A=abde n@- m@6 n@0 B=pqrst A! B!|abce,abcetqsr,btqsrd,btqsrd,btqsrdm,nbtqsrdm,nabtqsrdme,nabpqrdmest
A=bead A! n@7 B=prtq B! B=- A=dba A! n@2 n@6 A=bcd B! A!|bead,beadn,beadnprtq,dnprtqba,dpnrtqba,dprtqbna,dbna,bncd
A=dec A! B=pqrs A=bd A=abce n@- A! B!|dec,dec,abce,abcepqrs
A=abce A! B%rst n@3 A=abcde B! A=ab B%pqrst B! A!|abce,abcne,abcnerst,abcnepqrst,abnpqrst
A=cebd A! B=qrt A=acd A=acd m@4 m@6 B=qtpr B! A!|cebd,cebdm,cebdm,cebdmqtpr,acdmqtpr
A=ade A! B=pqrs/t m@- n@2 B!|ade,ade,adne,adnepqrst
A=ebac A! B=qsp m@0 B! B=qtr A=bce m@3 A! B!|ebac,mebac,mebacqsp,ebamcqsp,bmcqspe,bmcqetr
A%aceb A! A%ab n@4 A! B=p/rst B!|aceb,acebn,abn,abnprst
A=abcde A! A=cedb B?rtq B! d> m@7 A!|abcde,abcde,abce,abcem,cemdb
A=cda A! n@4 n@- n@5 m@- n@1 A=cbe m@- A!|cda,cdan,cda,cdan,cdan,cnda,cnda,cnbe
A=abc A! B?qrst A=abc n@1 B=pqrs A! B=qtr m@- B!|abc,anbc,anbc,anbc,anbcqtr
A=ae A! n@6 B=- m@- A=abcde e@3 B! A!|ae,aen,aen,ane,ane,anbcde
A=cb A! m@3 A=bdeac m@- B=rp B! A!|cb,cbm,cb,cbrp,brpdeac
A=aebc A! B%pqrst A=bd A=acdeb c> n@2 A! B!|aebc,aeb,aenb,andeb,andebpqrst
A%cde A! A%cdba B=qtsp/_ m@5 n@4 B! n@- A!|cde,cdem,cdemn,cdemnqtsp,cdemqtsp,cdbmqtspa
A=acdeb A! A=acde n@1 B=qr e@0 A! B!|acdeb,ancdeb,eancdb,eancd,eancdqr
A=bcd A! B=- B=prs/_ B! B=prs/_ B!|bcd,bcdprs,bcdprs
A%ab A! m@2 A%bad A!|ab,abm,bamd
A=cba A! B%rst B! n@3 B%rst B!|cba,cbarst,cbanrst,cbanrst
A=acd A! n@1 B%tsr n@3 B%qtr B! B%pqr A=bde B! A!|acd,ancd,acdn,acdnqtr,acdnpqr,bdnpqre
A%cdeab A! n@- B=qst n@0 A%ac B! A! A%cdba a@6 A!|cdeab,cdeab,ncdeab,ncdeabqst,nacqst,ncqsta,ndqstcba
A=dea A! m@2 B=trq B! B=qr A=be B~ n@0 A!|dea,dema,dematrq,dema,ndema,nbem
A%abe A! A%ade B%rqst A! A%abcd A! B!|abe,ade,abcd,abcdrqst
A=ba A! B=qrst A=dbeca A! m@1 B=pqrst B=tsqp n@6 B!|ba,dbeca,dmbeca,dmbecan,dmbecantsqp
A=bdea A! m@- B%rq B%rt A=acd B! m@2 B%ps B%pqst m@- B%rstq A! B!|bdea,bdea,bdeart,bdmeart,bdeart,artcd,arscdtq
A%aed A! n@6 A%ade B=- n@3 m@7 B! A%cde A! A%edb A!|aed,aedn,aedn,aednm,aednm,cdenm,edbnm
A=bd A! m@2 A=_ n@3 B=psq A! A=_ A! B!|bd,bdm,bdmn,mn,mn,mnpsq
A%abcde A! A%eacd B%rptsq n@4 c> A%bae A! m@- A%bcde B! A!|abcde,abcdne,abdne,ban,ban,banrptsq,bcnrptsqe
A%cdeab A! n@8 A%ade A!|cdeab,cdeabn,aden
A%bcd A! B=- B! A%abde A! B~ n@- n@1|bcd,bcd,abde,abde,abde,anbde
A%bce A! A%abcde A%edb A! A%abde A!|bce,edb,abde
A=abde A! m@0 A=abcde m@8 A! B%sptq B!|abde,mabde,abdem,abcdem,abcdemsptq
A%edba A! A%db A%abe B=- A%ade n@- m@- B! A!|edba,edba,edba,edba,ade
A=_ A! B=psr B=p B! n@3 n@7 A=abcd B=qrs A! B!|_,p,pn,pn,pnabcd,nabcdqrs
A=edab A! B%pqs m@2 n@0 A=ac B! A!|edab,edmab,nedmab,nedmabpqs,nmapqsc
A=abcd A! A=eadb B%ptqs A! B!|abcd,eadb,eadbptqs
A=bacd A! n@5 n@5 A=acde B%rst A=bda m@- A! B!|bacd,bacdn,bacdn,bacdn,bdna,bdnarst
A=ba A! B=tsrp n@0 A=ab m@1 B! A!|ba,nba,nmba,nmbatsrp,nmatsrpb
A=bce A! B=pq A=ebac n@1 B! n@2 A!|bce,bnce,bncepq,bcnepq,nepqbac
A%bae A! B=s/t m@- B! A%abe m@1 A!|bae,bae,baest,bmaest,ambest
A=debc A! B=rp B! n@3 A=abcde e@6 B=trs B=qsp B! A!|debc,debcrp,debncrp,dbncrpe,dbncqspe,abncqspde
A=abde A! A=abc A!|abde,abc
A=abcde A! n@4 B=- B! n@7|abcde,abcdne,abcdne,abcden
A=dacb A! B%pqrst m@2 A=eab A! m@3 A=abde e> A! B!|dacb,damcb,eamb,eabm,abm,abmde,abmdepqrst
A=bde A! A=abd A=bcde B%qrp A! B!|bde,bcde,bcdeqrp
A=dce A! B%qrst A=abcde B%p B! A!|dce,dcep,abcdep
A=edbac A! A=da A! B=qp/s m@1 m@2 B!|edbac,da,dma,dam,damqps
A%ec A! A%dae A! B=s/qt A%bec B! A!|ec,dae,daesqt,becsqt
A%edabc A! m@- A%cbae m@0 A%abd A!|edabc,edabc,medabc,mabd
A=edac A! A=dbea m@7 m@0 B=rt A! B!|edac,edacm,medac,mdbea,mdbeart
A%abd A! B=sqrt A%acde A! A%abde A! B! A%ed A!|abd,acde,abde,abdesqrt,edsqrt
A=abc A! B=pqrs A=bdcae B! A=eb m@- B=pqrt A=aed B~ A!|abc,abcpqrs,abcpqrs,abc,aed
A=cedb A! n@7 n@1 B%pqrst m@5 B!|cedb,cedbn,cnedb,cnedbm,cnedbmpqrst
A=abde A! n@7 B%pqr B!|abde,abden,abdenpqr
A=ea A! A=edab n@5 A! m@8 A=acd A=ab m@5 A!|ea,ean,edanb,edanbm,edanbm,anbm
A%abc A! A%acde B=_/t B! A! B=- m@- n@- n@7 A%_ m@2 B! A!|abc,abct,acdte,acdte,acdte,acdten,acmdten,acmden,mn
A=abcde A! n@0 B=- B! A=edb B=ts/_ B! n@2 d@3 n@- A=becad A!|abcde,nabcde,nabcde,nabcdets,abncdets,abndcets,abdcets,betscad
A%ace A! B%pqrst A%deacb A%bcde A! A%de n@2 A! B!|ace,bcde,bcnde,den,denpqrst
A%abe A! m@7 B=qspr m@1 A%ad B! A!|abe,abem,ambe,ambeqspr,amdqspr
A%db A! A%ceb A! A%abcde n@- B%tpqr B! B%prst A! B!|db,ceb,ceb,cebtpqr,abctpqrde,abcprstde
A%ebcda A! n@0 n@1 n@4 m@- A%ceab A!|ebcda,nebcda,enbcda,ebcdna,ebcdna,ceabn
A=db A! B=sp B! n@5 B=srpt B!|db,dbsp,dbspn,dbsrpnt
A%daec A! m@8 m@4 m@2 B=- B=pqrst/_ B! B=_/qtps A%abcde B=_/rqpt n@2 B! A!|daec,daecm,daecm,damec,damecpqrst,danmecpqrst,danmecrqpt,abnmcdrqpte
A=becd A! m@6 A=abde m@8 B=qtpr/_ B! n@7 A!|becd,becdm,becdm,becdmqtpr,becdmqtnpr,abdmqtnpre
A=abde A! B%sq B! n@0 B%tsqp B%pqrst A=bcd B! A!|abde,abdesq,nabdesq,nabdepqrst,nbcdpqrst
A=ebac A! m@- B=pqr/st A=ecd A! B=_/pqrst A=abd m@- A! B! B=- B!|ebac,ebac,ecd,ecd,abd,abdpqrst,abd
A=bcad A! A=bcd A! n@6|bcad,bcd,bcdn
A=abcde A! B=_/pqs n@- A=abcde B! B=pq/st m@4 B=qrs/t m@5 A! B!|abcde,abcde,abcdepqs,abcdmepqs,abcdempqs,abcdempqs,abcdemqrst
A=db A! n@4 A=cde A! A=abcd A!|db,dbn,cdne,abcdn
A=bcde A! A=bcde m@1 B%pqst A=abcde A! B!|bcde,bmcde,abmcde,abmcdepqst
A%edbc A! A%bde n@2 B=ptr/qs B! B=p/rt B! n@3 n@3 A! A%a m@5 A!|edbc,ednbc,ednbcptrqs,ednbcprt,edbncprt,edbncprt,bdenprt,bdenpmrt,anpmrt
A%abcde A! A%aeb n@5 m@7 A! n@2 A%ad A!|abcde,abcden,abcdenm,aebnm,aenbm,adnm
A%aebd A! m@1 A%acde n@- B=qrst A! A%acd m@7 A%badc A! B!|aebd,amebd,amebd,amcde,acdem,badcm,badcmqrst
A%abce A! B=t/rp A%ecab a> B! m@4 n@4 A!|abce,bce,bcetrp,bcetmrp,bcetnmrp,cabtnmrp
A%cabe A! A%bde n@2 n@8 B=_/tsq A! B! B~ n@7 A%acdb A!|cabe,canbe,caben,bden,bdentsq,bden,bden,acdnb
A=ecb A! B=prts A=dab n@6 B=rt B! B=pqrt A! B! B=qt B!|ecb,ecbn,ecbnrt,dabnrt,dabnpqrt,dabnqt
A=bcde A! B%qrt B! B%qrs n@8 m@8 q@0 B!|bcde,bcdeqrt,bcdeqrtn,bcdeqrtnm,qbcdertnm,qbcdersnm
A=bc A! A=ace m@- A!|bc,bc,ace
A=acde A! B%pqst B! A=ecd B%qs B! A!|acde,acdepqst,acdeqs,eqscd
A=bcd A! B?tqr m@- m@6 m@8 m@- A=ab A! A=deab B%rst B%s B! A!|bcd,bcd,bcdm,bcdm,bcd,ab,abs,deabs
A=ace A! n@7 A=dace A! B=- m@5 A=bcde B=pq/rt B! A!|ace,acen,dacen,dacenm,dacenmpqrt,bcdenmpqrt
A=bade A! m@- A=dcea m@3 A!|bade,bade,badme,dmcea
A=abcde A! n@7 B%pst B%qsr m@- B%qrst n@4 m@3 A=bcde B! A!|abcde,abcden,abcden,abcdne,abcmdne,abcmdneqrst,bcmdneqrst
A=ac A! B=t/_ B! n@0 m@- B=psq/_ B!|ac,act,nact,nact,nacpsq
A=abcde A! B=p/st B! B=qs/_ B! A=ebdc A!|abcde,abcdepst,abcdeqs,eqsbdc
A=bde A! B=_/r A=ace m@3 B! B=_/psr n@0 A=bcade A=ebdc B! n@8 A!|bde,bdem,bdemr,nbdemr,nbdempsr,bdempsrn,empsrnbdc
A=abcd A! n@0 B=rsptq B=pqrst n@8 n@5 A=ec A! B! B=pst B!|abcd,nabcd,abcdn,abcdn,ecn,ecnpqrst,ecnpst
A=abcde A! B=pr A=beca A! B=pqrt B!|abcde,beca,becapqrt
A=ad A! A=abce m@7 B%prst n@1 m@6 A! B! n@8|ad,adm,andm,andm,anmbce,anmbceprst,ambceprsnt
A=bdae A! B%pqrt B!|bdae,bdaepqrt
A=cdbea A! A=cde m@7 B=ptqr B?rst m@2 B! A!|cdbea,cdbeam,cdmbea,cdmbea,cdme
A=abcde A! A=adce m@- A=ca a@4 A! B?qrt A=bde B! m@1 A!|abcde,abcde,bcdea,ca,ca,cma,mbde
A=edc A! m@6 B%tqp m@6 n@5 B! n@6 B%qst p@3 B!|edc,edcm,edcm,edcmn,edcmntqp,edcmtqnp,edcpmtqn,edctmqsn
A=cdae A! A=edca m@7 B=sptqr B! d> B=qtps A=acde a@1 A! B!|cdae,cdaem,cdaemsptqr,caemsptqr,caemsptqr,acdemsptqr,acdemqtps
A%ebdc A! B%pstr A%ade A%eca A! B!|ebdc,eca,ecapstr
A%bcde A! B%pqrst n@5 m@5 n@7 B! n@0|bcde,bcden,bcdenm,bcdemn,bcdemnpqrst,nbcdempqrst
A=adb A! A=abe A! B=qrst A=bcade m@0 m@3 A! B=pqrt B!|adb,abe,mabe,abem,bcadem,bcadempqrt
A=cd A! B=pqs A=bade B! m@0 B=ts m@0 B! A!|cd,cdpqs,mcdpqs,mcdpqs,mcdts,mbadtse
A=abd A! B=trsp/q A=acde A! A=eb m@3 A=bad B! A=bde B=pqrs/_ A! B!|abd,acde,acdme,acdmetrspq,bdmetrspq,bdmepqrs
A=ad A! A=bcd A! B%tpq B! A=deac B%tq B! A!|ad,bcd,bcdtpq,bcdtq,dtqeac
A%abce A! A%cdab A! A%abd B=pt m@8 B! B=qt A! B!|abce,cdab,cdabm,cdabmpt,abdmpt,abdmqt
A=dcbe A! m@7 A=cda B%prt B! n@6 B%rpt B?tpr A! B!|dcbe,dcbem,dcbemprt,dcbempnrt,cmpnrtda,cmnda
A=abce A! n@2 m@2 n@0 A=a A!|abce,abnce,abmnce,nabmce,nam
A=abde A! B=- B! n@7 B~ A=aed A!|abde,abde,abden,abden,aend
A=dca A! n@1 n@- A=eca n@1 A!|dca,dnca,dca,dnca,neca
A=cdeb A! A=eac m@0 n@3 A! B=prt B! A=abcd A!|cdeb,mcdeb,mcdneb,mneac,mneacprt,mnabcprtd
A%bce A! B%pt A%bcde A! A%abcde A! B!|bce,bcde,abcde,abcdept
A%d A! n@7 B=t/r B! A%bdcae A! m@7 B=pqs/t B!|d,dn,dntr,bntrdcae,bntrdcame,bndcamepqst
A=caeb A! n@- A=cbed n@- A! m@4 B=- B!|caeb,caeb,caeb,cbed,cbedm,cbedm
A=ce A! B=- n@0 n@4 n@8 B! m@4|ce,nce,cen,cen,cen,cenm
A=abce A! A=bda A! m@7 A=c m@8 A! n@5 A=cb m@- B=srq A! B!|abce,bda,bdam,bdam,mc,mcn,cn,cnb,cnbsrq
A=eda A! B%pqrst A=ade n@- B! n@2 n@8 n@7 m@3 A!|eda,eda,edapqrst,ednapqrst,edapqrstn,edapqrsnt,edampqrsnt,ampqrsntde
A=bdc A! A=a A=ad n@5 n@5 n@2 m@- B=pqst A! B!|bdc,bdcn,bdcn,bdnc,bdnc,adn,adnpqst
A=adec A! A=bcd B%pqrst B! A=abcd B%qrst B%qrpt B%pqrst A! B!|adec,adecpqrst,abcpqrstd,abcpqrstd
A=aedc A! A=edacb A! n@- B=rst n@7 A=bced B=pt n@4 B=pqrt A! B!|aedc,edacb,edacb,edacbn,edacnb,nbced,nbcedpqrt
A=ad A! A=bdc m@5 B%tqsrp B! B%q n@- B! B%tpsq A! B!|ad,adm,admtqsrp,admtqsrp,admq,bdmqc,bdmtcpsq
A=acd A! m@1 B=s A=e B=sr B=r B! A!|acd,amcd,amcdr,mre
A%bce A! m@8 n@4 B=pqrst n@8 n@6 m@0 B!|bce,bcem,bcemn,bcemn,bcemn,mbcen,mbcenpqrst
A=edb A! A=de n@- A! A=bec A=ce m@1 A!|edb,edb,de,dme,mce
A=ecd A! A=abcde B=p/sqr B! m@- A! A=ab A!|ecd,ecdpsqr,ecdpsqr,abcdpsqre,abpsqr
A=ce A! n@- B%rs A=debca B! A!|ce,ce,cers,dersbca
A=caebd A! B?ptrs A=abce A! B! A=cad B=qrt B! A!|caebd,abce,abce,abceqrt,cqrtad
A=abc A! A=acde a@6 B%pqrst A! B!|abc,bca,cade,cadepqrst
A=ade A! A=abc A=a A! A=bcd A!|ade,a,bcd
A=e A! B=qst m@1 A=dba n@7 m@4 B! B=prs B! m@8 A=bdae A!|e,em,emn,enm,enmqst,enmprs,enprsm,bdaenprsm
A=ce A! B=- B! A=abcde m@6 A=c A! A=abc B=prst A! B!|ce,ce,cem,cm,abcm,abcmprst
A=dc A! n@1 B=- B! B=p/qrst A=acde A! n@5 B=prs/_ B! m@8|dc,dnc,dnc,nacde,acden,acdenprs,acdenprsm
A%bcad A! B%qrs A%edba B! c> A!|bcad,bcadqrs,badqrs,ebaqrs
A=caeb A! A=cde B=qt/p B=ts/rp B! A!|caeb,caebtsrp,cdetsrp
A%dae A! m@2 A%aedbc B=rpqt B=ps A%ade B! A!|dae,dame,dameps,admeps
A=bc A! B=pts B! A=dab m@0 A! A=cbdae n@6 A!|bc,bcpts,mbcpts,mdabpts,mdabptns,mcbptnsdae
A%cde A! B=qs n@6 B! B=tpsrq B!|cde,cden,cdenqs,cdentpsrq
A=bcde A! B%sqr A=debc n@7 n@5 A! B!|bcde,bcden,bcden,denbc,denbcsqr
A%bcde A! m@8 m@- m@1 m@2 B%pqrt A%bed A! B!|bcde,bcdem,bcde,bmcde,bcmde,bemd,bemdpqrt
A%ade A! A%bc A%abc n@7 A! B=qst m@0 B! n@0 B=qtp B!|ade,aden,abcn,mabcn,mabcnqst,nmabcqst,nmabcqtp
A%cde A! B%pqr B! A%ade B%prt p> B! A%acde A! B%srqpt B!|cde,cdepqr,cdeqr,cdert,acdrte,acdrqept
A%abc A! B=qr/_ n@5 n@2 A%ae B! B?pqrst m@1 A%ba A! A%abcd n@7 A! B!|abc,abcn,abnc,abncqr,ambncqr,bmanqr,bmaqrn,ambqrncd,ambncd
A=caed A! A=ebda B=qp B=rqst B?pqrst m@- B! A!|caed,caed,caed,ebda
A%ebda A! A%bcd A!|ebda,bcd
A=abcd A! B%tqr m@0 B%qtsr m@2 B!|abcd,mabcd,abmcd,abmcdqtsr
A%abcd A! A%bad B%rqp m@8 B! A!|abcd,abcdm,abcdmrqp,badmrqp
A=ace A! A=abde A! B%prts A=ace m@- B! A!|ace,abde,abde,abdeprts,aceprts
A=dbace A! B%rt m@0 B! B%stq A=b m@- A! B! m@5|dbace,mdbace,mdbacert,dbacert,brt,bstq,bstqm
A=ad A! B%t B! n@7 n@2 B%qr A=abce B! A! m@-|ad,adt,adtn,adnt,adnqr,anqrbce,anqrbce
A=abcde A! n@7 A=abcde a> n@- A!|abcde,abcden,bcden,bcde,bcde
A=abcde A! m@4 m@- A=bce B=ps/t B! A=bcd A!|abcde,abcdme,abcde,abcdepst,bcdpst
A=deb A! A=bcead m@3 B%rs B! n@0 A!|deb,debm,debmrs,ndebmrs,nbmrscead
A=acd A! A=abde A=cd B=q/rt a@3 m@6 A! A=bca A=abc n@5 A! B!|acd,cda,cdam,cdm,cdmn,abcmn,abcmnqrt
A=cabd A! A=d m@- A! B=pqrs A=acde B! A!|cabd,cabd,d,dpqrs,acdpqrse
A=ad A! B?qsr m@- A=abcde B! B=_/prs n@- n@0 A! m@6 A=de A! B!|ad,ad,ad,ad,nad,nabcde,nabcdem,ndem,ndemprs
A=aecb A! A=bcde B=q A=ade B! A!|aecb,aecbq,adeq
A=abe A! B=pr A=bcd B=qt B! A! A=abcd B~ A!|abe,abeqt,bqtcd,bcd,abcd
A%de A! B=qpr n@- B! A%eabd n@- B=- B=- A! B!|de,de,deqpr,deqpr,eaqprbd,eabd
A=dabc A! n@0 n@0 m@8 m@3 m@7 A=abed B=- A! B!|dabc,ndabc,ndabc,ndabcm,ndambc,ndabcm,nabmed,nabmed
A=b A! B=qs/tp A=acde B! n@2 B=qr/st m@8 A! B!|b,bqstp,bqnstp,bqnstpm,qnstpmacde,qnstmacder
A%acde A! A%abcde n@2 A! B?qptr m@6 n@- B! A%abce B=rts/pq A%abd B! A!|acde,acnde,abncde,abncdem,abcdem,abcdem,abcdemrtspq,abdmrtspq
A=acdb A! A=bdca A!|acdb,bdca
A=acde A! A=e B%pqt n@1 A! B!|acde,ancde,ne,nepqt
A=bae A! B?pqrt A=bce m@1 n@8 m@- A! B!|bae,bmae,bmaen,baen,bcen,bcen
A=d A! B=- B! n@5 A=abd B=p/s m@4 B! B=qp/rst B! A!|d,d,dn,dnm,dnmps,dnmqprst,abdnmqprst
A=bae A! A=dc m@3 A!|bae,baem,mdc
A=bda A! A=ebac B=qrts m@7 B! A!|bda,bdam,bdamqrts,ebamqrtsc
A=dc A! B=rqs A=daceb A! A=cdea A! B!|dc,daceb,cdea,cdearqs
A=bd A! B=pqrt m@5 B!|bd,bdm,bdmpqrt
A=edbc A! B=pst n@5 A=abcd A! B!|edbc,edbcn,abcnd,abcndpst
A%abde A! A%cadb n@4 B%prts A%dbe A%beda A! B!|abde,abden,bedan,bedanprts
A=abcde A! n@5 B=pq A=ace A! A=be m@8 B=ps A! B!|abcde,abcden,acen,acenm,benm,benmps
A=edabc A! A=ade B=- n@- A! B!|edabc,edabc,ade,ade
A%aeb A! n@- A%becd n@7 b> e@8 A!|aeb,aeb,aebn,aen,ane,bned
A=ebda A! A=daecb n@6 a> A!|ebda,ebdan,ebdn,dnecb
A=bce A! m@3 B=qr/t B! m@- B~|bce,bcem,bcemqrt,bceqrt,bce
A=bed A! A=bcd B=pqst n@4 A=cabd B! A!|bed,bedn,bednpqst,cabdnpqst
A=bdae A! A=bad n@6 A! n@1 A=ab A! B=qrs B!|bdae,bdaen,band,bnad,nab,nabqrs
A=abcde A! n@4 A=abce A!|abcde,abcdne,abcne
A%bedac A! B?rspt A%bcad m@- n@0 n@7 m@2 B=prs m@8 B! A!|bedac,bedac,nbedac,bedacn,bemdacn,bedacnm,bedacnmprs,bcadnmprs
A=bce A! B=rtqsp n@3 B! A=abcde A! B=- m@5 m@5 B~|bce,bcen,bcenrtqsp,abcdenrtqsp,abcdemnrtqsp,abcdemnrtqsp,abcdemn
A=abd A! B=qpst A=bea B! m@- B=ptq n@2 B! A!|abd,abdqpst,abdqpst,abndqpst,abndptq,bnptqea
A=bcd A! B=tsr m@4 B! n@2 B=qsr n@- B!|bcd,bcdm,bcdmtsr,bcndmtsr,bcdmtsr,bcdmqsr
A=abcde A! A=abe B=r n@6 A! m@- B!|abcde,abcden,aben,aben,abenr
A%bcde A! A%abc B=st B! A! A%bcde A%abde A!|bcde,bcdest,abcst,abdste
A=abc A! n@- m@4 B=prt B=- n@5 B!|abc,abc,abcm,abcmn,abcmn
A=de A! B=_/rspq B=_/s B! A=de A!|de,des,des
A=dbc A! B=pqs A=abde m@2 d> B! B=ptqs A! n@5 p@5 q@5 B!|dbc,dbmc,bmc,bmcpqs,abmpqsde,abmpqnsde,abmqnpsde,abmnpqsde,abmnptqsde
A%ba A! B%prst m@2 A%bde a> n@- B! A%dcb A!|ba,bam,bm,bm,bmprst,dmprstb
A=ade A! n@5 m@4 A=acde m@7 B=strq B=rtp A! B!|ade,aden,adenm,adenm,acdenm,acdenmrtp
A=cde A! A=adb A! A=abcd A=cde A=abcde A! B=_/qp B! B~|cde,adb,abcde,abcdeqp,abcde
A=bedac A! A=ceadb A! B%s A=ca B! A!|bedac,ceadb,ceadbs,cas
A=adc A! A=abcde B%rsp B! m@3 B%qrst n@- B! B%qrst A! B!|adc,adcrsp,adcmrsp,adcmrsp,adcmqrst,abcmqrstde,abcmqrstde
A%dec A! B=pqrt m@8 m@0 n@5 B!|dec,decm,mdec,mdecn,mdecnpqrt
A=acb A! B=pqt B! n@- m@- n@-|acb,acbpqt,acbpqt,acbpqt,acbpqt
A=acd A! A=cd n@8 m@6 B=pr A=abcd A=cab B! A!|acd,acdn,acdnm,acdnmpr,cnmprab
A=abcd A! A=c B=prst m@1 A=de B=pqrst A! B!|abcd,ambcd,mde,mdepqrst
A=eabd A! m@- A=abcde e> m@2 A=bcae A!|eabd,eabd,abd,abmd,bmcae
A=bcd A! B%qpt A=abcde B! B%qt B! B~ A!|bcd,bcdqpt,bcdqt,bcd,abcde
A%abce A! A%b B=prt n@4 A! B! A%acde n@4 A! B=pqrs B=- B!|abce,abcen,bn,bnprt,bprtn,aprtncde,ancde
A=ade A! n@8 m@0 m@6 B=s/p B! m@5 B=_/qrp B!|ade,aden,maden,adenm,adenmsp,adensmp,adenmqrp
A=abde A! A=dacb A! B?rsqp A=acde n@- m@3 B=rqts B! A!|abde,dacb,dacb,dacmb,dacmbrqts,acmrqtsde
A%dbea A! m@3 B=qstr B!|dbea,dbema,dbemaqstr
A=_ A! A=bcd n@1 n@0 B=pqrt m@0 m@3 B! A!|_,n,n,mn,nm,nmpqrt,nmpqrtbcd
A=abdc A! n@3 n@- A=d m@8 A!|abdc,abdnc,abdc,abdcm,dm
A%adec A! A%cbd A%eacb A! A%bcd A! n@0 A%abde B=sqtrp B! A!|adec,eacb,bcd,nbcd,nbcdsqtrp,nabdsqtrpe
A%abc A! B=rqt A%abcde B! B~ A!|abc,abcrqt,abc,abcde
A=cea A! n@1 m@5 B?pqrst A=ab A! A=cea B! B=p/s B~ A!|cea,cnea,cneam,namb,namb,namb,nceam
A%acbed A! B=pt A%abcd n@1 B! m@6 A%be B~ A!|acbed,ancbed,ancbedpt,ancbedmpt,ancbedm,bnem
A=bac A! A=bc m@- m@2 n@2 A!|bac,bac,bamc,banmc,bnmc
A=ec A! n@1 B%rtqp A=bed m@- B! A!|ec,enc,enc,encrtqp,benrtqpd
A=abc A! n@1 A=dabc n@4 c> B=r/pq n@4 B! A!|abc,anbc,abcn,abn,abn,abnrpq,dabnrpq
A%bea A! B=- n@3 n@4 B!|bea,bean,bean,bean
A=ecbd A! B=rt B! B=rptq n@1 B!|ecbd,ecbdrt,encbdrt,encbdrptq
A%acde A! m@0 B=pst A%abce A! A%abcde B! n@6 A! A%ade a> A!|acde,macde,mabce,mabcepst,mabcepnst,mabcdpnste,mbcdpnste,mdepnst
A%abcde A! m@6 B=tqp B! A%abcde B=qs n@- A%edb B~ c@6 A!|abcde,abcdem,abcdemtqp,abcdemtqp,abcdem,abdemc,edmb
A=abd A! A=bc B%rstp n@2 m@- m@0 m@8 n@- A! B!|abd,abnd,abnd,mabnd,abndm,abdm,bmc,bmcrstp
A=ecdb A! A=abcd b@3 m@8 A! m@6 m@1|ecdb,ecdb,ecdbm,abmcd,abcdm,ambcd
A=abe A! m@0 B=pst B! A=ecab A!|abe,mabe,mabepst,mepstcab
A%dceb A! B=spt A%abd A%eabc A%bcd d@2 n@- B! A!|dceb,cedb,cedb,cedbspt,cdbspt
A=a A! A=abcde A! B=tpqr A=abcd A! A=bcde B=sqp n@5 B! A!|a,abcde,abcd,abcdn,abcdnsqp,bcdnsqpe
A=dcab A! n@1 A=abcde A!|dcab,dncab,nabcde
A=ecb A! B=pqr/st A=bc A! n@2 B! B=_/srt B! n@3|ecb,bc,bcn,bcnpqrst,bcnsrt,bcsnrt
A=eab A! A=bde B=qrpst A! B!|eab,bde,bdeqrpst
A=bcde A! A=dbe n@4 m@3 A!|bcde,bcden,bcdmen,dmben
A%abcd A! A%abcd B=- B=tqrsp m@8 m@0 A%bdca A! A%abce A! B!|abcd,abcdm,mabcd,mbdca,mabce,mabcetqrsp
A=eda A! B%pstqr A=bcde A=abd B! B%qtrp B%rst B! a> B%pqst A=abcd B! A!|eda,edapstqr,edarst,edrst,edpqst,pqstbcd
A=ebca A! A=abcde e@6 n@6 B=_/tqr B! A!|ebca,bcae,bcaen,bcaentqr,antqrbcde
A=bce A! m@8 B%trsp m@5 B%qsrp m@6 B! B%rqtp B!|bce,bcem,bcem,bcem,bcemqsrp,bcemrqtp
A%abcde A! m@1 B?tsrqp A%acd m@- B! A!|abcde,ambcde,abcde,abcde,acd
A%abcd A! A%dcb m@- B=pt B! B=pqrs B=pqrst A! A%bde B! A!|abcd,abcd,abcdpt,dcbpt,dcbpqrst,bdepqrst
A=abcde A! A=ae n@6 A=a B=pqst B! a@5 A! m@-|abcde,abcden,abcdenpqst,bcdenapqst,napqst,napqst
A%edbc A! A%bd B?rqp A%ade m@1 A! B!|edbc,emdbc,amde,amde
A=abce A! B%tqrs A=bac A=bcde m@- B! B%pqrs B! A!|abce,abce,abcetqrs,abcepqrs,bcdepqrs
A=ade A! m@- n@7 m@6 B%tpq B!|ade,ade,aden,adenm,adenmtpq
A%cb A! B=prst B! B=- A%abcde n@1 A! B!|cb,cbprst,cnbprst,anbprstcde,anbcde
A=abcde A! n@5 A=dcbe A! A=abc m@- A!|abcde,abcden,dcben,dcben,abnc
A=abcd A! n@0 A=abd m@7 A!|abcd,nabcd,nabcdm,nabdm
A=abcde A! A=abc n@- A=abcde e> B=pst B! A!|abcde,abcde,abcd,abcdpst,abcdpst
A=bcde A! n@1 A=abcde n@- B=rst n@2 B=qrt B! A!|bcde,bncde,bcde,bcnde,bcndeqrt,abcndeqrt
A=bcde A! A=bc A! A=ed B=qrst m@0 A! B!|bcde,bc,mbc,med,medqrst
A=daeb A! m@8 A=bce B%sqrp n@6 m@7 B%qrp B! A!|daeb,daebm,daebmn,daebnm,daebnmqrp,bnmqrpce
A%dabc A! B=qrt A%cde B?rqt B! B?st A! m@4 B!|dabc,dabc,cde,cdem,cdem
A=caed A! A=cabe A! B=_/prt B!|caed,cabe,cabeprt
A%edca A! A%caeb B%pst n@0 B%rt B! A%bcd A! B%pqrst B~ n@-|edca,nedca,nedcart,nbcdrt,nbcd,bcd
A=bcd A! n@6 A=abde B=pqrst A! B! n@- n@7 n@- B~|bcd,bcdn,abdne,abdnepqrst,abdepqrst,abdepqrnst,abdepqrst,abde
A=dceb A! n@3 B=qst m@4 B=sqr n@0 n@- A=ecadb n@- B! A!|dceb,dcenb,dcenmb,ndcemb,dcemb,dcemb,dcembsqr,emcadbsqr
A%bce A! B%str B! A%cb B~ n@- A!|bce,bcestr,bce,bce,cb
A=aec A! B%qrst B%qt A=bce B! m@0 m@- A!|aec,aecqt,maecqt,aecqt,bcqte
A%abe A! n@0 A%de A! m@2 B=qtps B!|abe,nabe,nde,ndme,ndmeqtps
A=cb A! B%pqrs n@7 n@0 n@7 m@- A=ade B! m@7 n@- A!|cb,cbn,ncb,cbn,cbn,cbnpqrs,cbnpqrsm,cbpqrsm,pqrsmade
A=abc A! m@2 n@- B=pqrs m@4 B!|abc,abmc,abmc,abcm,abcmpqrs
A=abcde A! n@0 B=qs/t n@7 n@1 A=bc A! A=bc B=_/pqrt A! B!|abcde,nabcde,abcden,anbcde,nbc,nbc,nbcpqrt
A%deac A! A%bd a@4 B=sqprt n@7 B! A! n@3|deac,deca,decan,decansqprt,bdnsqprt,bdsnqprt
A=aed A! A=ebacd A!|aed,ebacd
A=da A! A=bcde A! n@0 B=pq A=_ m@- B=tsqr B! A!|da,bcde,nbcde,nbcde,nbcdetsqr,ntsqr
A=adb A! B%pqrs n@6 n@8 n@5 B! A=abcde A!|adb,adbn,adbn,adbn,adbnpqrs,abnpqrscde
A=acde A! B=rpstq B! n@5 A=abce A!|acde,acderpstq,acdernpstq,abcernpstq
A=e A! B=pqst m@2 B=ptsr A=abc A! B!|e,em,mabc,mabcptsr
A=abde A! n@5 A=abc m@3 B=rtqp A! B!|abde,abden,abdmen,abmnc,abmncrtqp
A=acdb A! n@3 A=abcde B%qst d@7 B! A=acd A! B%pqrst n@6 A=dabe A! B!|acdb,acdnb,acnbd,acnbdqst,acndqst,acdqstn,dqstnabe,dpqrnabest
A%bcd A! n@3 B=sr n@- B!|bcd,bcdn,bcd,bcdsr
A=ade A! A=abce n@1 A! n@8 B=pt m@- A=eabdc A! B!|ade,ande,anbce,abcen,abcen,enabdc,enabdcpt
A=ace A! B%st m@3 B%pqt B%rps A=dbae B! B%pqrst m@8 A=ab A! B!|ace,acem,acemrps,acerpsm,arpsmb,apqrmbst
A=dea A! A=c m@8 m@2 m@7 A!|dea,deam,dema,deam,mc
A=eabdc A! A=cbade c> n@3 B=tr/q m@5 A! B!|eabdc,eabd,eabnd,eabndm,nmbade,nmbadetrq
A=acde A! A=dabe A! m@- A=bde m@8 A! m@- A=cbeda B=tpsq A! B!|acde,dabe,dabe,dabem,bdem,bde,cbeda,cbedatpsq
A=bcde A! m@4 A=ceadb n@- B=- B! B=pqrst B=srq A=bce A! B!|bcde,bcdem,bcdem,bcdem,bcem,bcemsrq
A%abcde A! B=qst A%acd A! m@4 B! A%cabe A!|abcde,acd,acdm,acdmqst,cabmqste
A=ad A! B?tr n@2 B! A=abc A!|ad,adn,adn,anbc
A=bcde A! A=abde B=rt/psq A! n@- m@4 A=abe n@5 B! A=daebc n@2 n@- A!|bcde,abde,abde,abdem,abdemn,abdemnrtpsq,abndemrtpsq,abdemrtpsq,daemrtpsqbc
A%cebd A! B%pqrst A%acde B! B%qsp m@5 B%pt A! B!|cebd,cebdpqrst,cebdpmqrst,acdepmqrst,acdepmt
A=be A! B%pqst m@0 A=acebd A=ac m@5 A! n@4 B!|be,mbe,bem,mac,macn,macnpqst
A=eac A! B=p m@6 A=ecabd B! B=ps m@7 A! B!|eac,eacm,eacmp,eacpm,ecpmabd,ecpmabds
A=abcd A! B=s/t n@8 B! B=ptrq/_ A=d m@2 A! A=ae B! A!|abcd,abcdn,abcdnst,abmcdnst,mdnst,mdnptrq,mnptrqae
A=abc A! B=rs m@- n@- m@- B! B=qt B!|abc,abc,abc,abc,abcrs,abcqt
A%eca A! B=qrs B! B~ A%cd A%ced A!|eca,ecaqrs,eca,ced
A=ead A! B=qst A=abd A=abcde A! B!|ead,abcde,abcdeqst
A=ced A! n@7 B=prst n@2 B!|ced,cedn,cend,cendprst
A=acde A! A=bcde m@8 A! A=abcde B=_/pqst B=ts/_ B?pqrst A! B!|acde,acdem,bcdem,abcdem,abcdem
A=adeb A! A=acde m@7 A! m@- A=ec B%pst A! m@2 B! B%strp B!|adeb,adebm,acdem,acde,ec,ecm,ecmpst,ecmstrp
A=dceba A! B=_/pr n@5 m@2 m@8 B!|dceba,dceban,dcmeban,dcebanm,dcebanmpr
A=abe A! A=ace m@4 m@1 A! A=e B=qs m@0 B=rt B! A!|abe,abem,ambe,amce,mace,macert,mert
A%eb A! m@2 A%e n@8 n@3 A!|eb,ebm,ebmn,ebmn,emn
A=beca A! A=bdc B%pqrs n@0 A! n@7 B!|beca,nbeca,nbdc,bdcn,bdcnpqrs
A%bced A! B?stq B! B~|bced,bced,bced
A=bd A! B=pqr/st A=ae A=acde n@8 A=edabc n@6 B! A!|bd,bdn,bdn,bdnpqrst,ednpqrstabc
A=abcde A! B%pqrs B! A=cbaed A! B%spq B! m@7 B~ n@1|abcde,abcdepqrs,cbaepqrsd,cbaespqd,cbaespqmd,cbaemd,cnbaemd
A=acd A! A=ce m@5 n@8 n@4 A!|acd,acdm,acdmn,acdmn,cmne
A%acde A! B%srq B%pqrst B! B%rqtp A%abde B! A!|acde,acdepqrst,acderqtp,abderqtp
A=dbae A! n@3 A=aceb A! B%rspqt A=edc n@3 B! B%qrs A! B!|dbae,dbane,anceb,acenb,acenbrspqt,enrspqtdc,enqrsdc
A=abcde A! m@- n@3 A=bde A=bcde A!|abcde,abcde,abcnde,bcnde
A%bade A! A%cb n@7 B%pqt B! n@5 B%tprq B! A%ad A!|bade,baden,badenpqt,badepnqt,badetnprq,adtnprq
A=abe A! n@- B=pqrst B=qrst B=pr B!|abe,abe,abepr
A%ceab A! B%tpsq B%qst n@6 m@7 m@3 B!|ceab,ceabn,ceabnm,ceambn,ceambnqst
A=bcde A! B=qrst B!|bcde,bcdeqrst
A=bce A! n@1 n@2 n@2 A=abdc A!|bce,bnce,bcne,bcne,abdcn
A=dab A! A=bc A! m@7 B=t/s A=dcbe B! A!|dab,bc,bcm,bcmts,dcmtsbe
A=ae A! n@4 n@5 B%pqrs A=ac A=abcd B%psr n@3 A=ebcd n@- A! B!|ae,aen,aen,aen,ae,ebcd,ebcdpsr
A=adebc A! n@6 A=ebd B%pqrst B%rqs B! A!|adebc,adebcn,adebcnrqs,ebnrqsd
A=dab A! m@4 A=abcde n@- A!|dab,dabm,dabm,abmcde
A=abe A! A=bce n@- B=stp B! B=r A! B!|abe,abe,abestp,bcestp,bcer
A=cda A! n@1 A=ed B=qrst B! A!|cda,cnda,cndaqrst,nedqrst
A=bcde A! B=pqrst B=pt B! A=baedc A!|bcde,bcdept,baeptdc
A%abcde A! A%abcde m@0 n@2 m@- B%trq A! B!|abcde,mabcde,manbcde,anbcde,anbcde,anbcdetrq
A=cdaeb A! n@6 B=- n@7 B! A=bdec n@4 A!|cdaeb,cdaebn,cdaebn,cdaebn,cdaenb,nbdec
A=ecad A! A=ae n@8 m@6 a> m@5 A!|ecad,ecadn,ecadnm,ecdnm,ecdnm,nme
A=b A! m@- A=bde B=pqrs B! A!|b,b,bpqrs,bpqrsde
A=ae A! n@4 n@3 B=_/rs B! m@4|ae,aen,aen,aenrs,aenrms
A=eadbc A! n@4 A=bacd m@7 B?qrst A=ade A=acde B! A! B~|eadbc,eadbnc,eadbncm,eadbncm,ancmde,ancmde
A%abcde A! A%cd n@4 m@- A! B=pqrst B!|abcde,abcdne,abcdne,cdn,cdnpqrst
A=baed A! n@- m@8 A=abdc m@1 e@1 A!|baed,baed,baedm,bmaed,bemad,mabdc
A=de A! m@- m@8 m@5|de,de,dem,dem
A%de A! n@1 B%tqs B! m@6 B%r B?ptqr B! B%ptsr B!|de,dne,dnetqs,dnetqsm,dnem,dnemptsr
A=ebad A! B%tqrp B! B%pr B! n@5 B~ m@-|ebad,ebadtqrp,ebadpr,ebadpnr,ebadn,ebadn
A%abce A! A%abde A! B=qrtp/_ B! B=q/ps A%abcd B~ A%aecb A%cdab m@7 A!|abce,abde,abdeqrtp,abde,abdem,cdabm
A=abcde A! A=ac n@2 m@- A! B?tq B!|abcde,abncde,abncde,anc,anc
A=adb A! A=aebdc m@- B=prs A! B=t A=bc B! B=- B! A!|adb,adb,aebdc,aebdct,aebdc,bc
A=bcd A! n@5 B=tps A=abcd A! A=beca A=abcde B! A!|bcd,bcdn,abcdn,abcdntps,abcdntpse
A=ed A! m@7 m@2 A=acde m@1 A!|ed,edm,edm,emd,macde
A=acde A! B=pqrst B! B=qtrsp B! B=qrst m@3 A=ecd B=pqs A! B!|acde,acdepqrst,acdeqtrsp,acdmeqtrsp,meqtrspcd,mepcdqs
A=acd A! A=bc B=rtsp m@- A! B! B~|acd,acd,bc,bcrtsp,bc
A=ebac A! B=pq/st A=abe c@3 A! B!|ebac,ebac,abe,abepqst
A=bc A! m@- A=abc B=prst B=pqrst B=qrst B! B=pqrt B! m@- A!|bc,bc,bcqrst,bcpqrt,bcpqrt,abcpqrt
A=ba A! B=rst B! n@5 B=qrst m@1 A=abe B! n@2 A! m@3|ba,barst,barstn,bmarstn,bmaqrstn,bmnaqrst,mnaqrstbe,naqmrstbe
A=abcde A! A=bcad B%tspq A! n@8 B! B%tsqr B!|abcde,bcad,bcadn,bcadntspq,bcadntsqr
A%abd A! m@4 B%pr n@7 A%aeb m@3 A! m@5 B!|abd,abdm,abdmn,abdmn,aebmn,aebnm,aebnmpr
A=cdba A! m@4 m@6 m@0 B=- B!|cdba,cdbam,cdbam,mcdba,mcdba
A=bad A! A=cbe n@6 m@4 A! A=bcde A!|bad,badn,badnm,cbnme,bnmcde
A=de A! n@7 B=prst B=ps A=abd B! A! B=pqst B! n@-|de,den,denps,abdnps,abdnpqst,abdpqst
A=dae A! B%prt B! m@- B~ A=becda A! A=abdc A!|dae,daeprt,daeprt,dae,becda,abdc
A=dcab A! B=- n@7 A=cdbea m@8 A! A=cdabe m@8 B! A!|dcab,dcabn,dcabnm,cdbnmea,cdbneam,cdbneam,cdnambe
A=ce A! A=beda B=_/qrt A! B!|ce,beda,bedaqrt
A%bdca A! B=qpr m@- B! A%acde A%bcd A!|bdca,bdca,bdcaqpr,bcdqpr
A%dbea A! B=- B! B?qtrs A%bd B! m@8 B~ A%bed A!|dbea,dbea,dbea,dbeam,dbeam,bedm
A%ead A! n@1 B=_/prs n@1 A%abe B! A!|ead,enad,enad,enadprs,anbeprs
A=bde A! A=cde A! B=pt B! A=ae A!|bde,cde,cdept,aept
A%beacd A! A%eab n@5 A! A%abd n@0 B=p/qs A! B!|beacd,beacdn,eabn,neab,nabd,nabdpqs
A=bac A! A=abcd a> B=pr/q A=abcd A! B!|bac,bc,bcd,bcdprq
A=aebcd A! m@- A=ade A=abcd m@3 b@1 m@5 A!|aebcd,aebcd,aebmcd,abemcd,abecdm,abcdm
A=eabd A! A=abce B=qrst A! A=ebd m@1 m@1 A=acde A! B!|eabd,abce,ambce,ambce,amcde,amcdeqrst
A=acde A! A=ac B=rqp m@7 A! B!|acde,acdem,acm,acmrqp
A%bcd A! B?prt A%de A%abcd B%st A! B! m@1 A%abd A!|bcd,abcd,abcdst,ambcdst,ambdst
A=adcbe A! B=prs m@8 B! B=pqt A=bcd n@8 A! B!|adcbe,adcbem,adcbemprs,adcbemprns,bmprnscd,bmpncdqt
A=bce A! n@- m@3 n@1 A=a B=srtp n@3 A! B!|bce,bce,bcem,bncem,bcenm,nma,nmasrtp
A%ad A! n@- n@- A%bce a> A%abce A!|ad,ad,ad,d,bce
A=abe A! A=edbc B?pqrs n@6 A! m@4 A=acde A! B=pqrt n@8 n@7 B!|abe,aben,endbc,endbmc,nmacde,macden,macden,macdenpqrt
A%ceda A! n@- A%bde A!|ceda,ceda,bde
A=badce A! B=tspq B! m@2 B=rs B!|badce,badcetspq,bamdcetspq,bamdcers
A=cbdae A! B=qs B! B~|cbdae,cbdaeqs,cbdae
A=eac A! A=aeb A! B%qpr m@- B!|eac,aeb,aeb,aebqpr
A=eca A! A=ead m@- B=_/pqrst B! c@1 e@6 A! A=ebda A!|eca,eca,ecapqrst,ecapqrst,capqrset,apqrsetd,pqrsetbda
A%cdab A! A%edba m@2 B=p/ts B! m@6 m@3 n@3 B~ A!|cdab,cdmab,cdmabpts,cdabptms,cdambpts,cdanmbpts,cdanmb,edbnma
A=abd A! B=- m@8 B! A=abc n@1 A!|abd,abdm,abdm,anbdm,anbmc
A%abcd A! A%dabc B=qrs B! A! A%bda n@6 A! m@6 n@7 B=qpsr B!|abcd,abcdqrs,dabcqrs,dabcqrns,bdaqrns,bdaqrnms,bdaqrmsn,bdaqmpsnr
A=bde A! B%_ B! B%pr B%prt n@8 A=bd B%qs A! B!|bde,bde,bden,bdn,bdnqs
A=c A! n@5 B?sqpt A=beacd B=ptr B! A!|c,cn,cnptr,beacnptrd
A=bcde A! n@8 B?srp B!|bcde,bcden,bcden
A%abde A! A%aed m@5 A! A%adecb B=st A! B!|abde,abdem,aedm,ademcb,ademcbst
A=badc A! A=ade m@8 b@8 A!|badc,badcm,adcmb,adme
A=cdeb A! A=bde A! A=ab A! B%qst m@0 B%pqst A=eacb A=cd B! A!|cdeb,bde,ab,mab,mabpqst,mpqstcd
A=cd A! B=_/rqt B! n@- m@- B=prst/_ A=ced n@3 B! B~ A!|cd,cdrqt,cdrqt,cdrqt,cdrnqt,cdnprst,cdn,cedn
A=bdc A! A=dabce m@- B=r A! B! A=ceab A! A=dea B~ A=bce A!|bdc,bdc,dabce,dabcer,cerab,ceab,bce
A=bcde A! n@- A=abe A! A=aebd m@1 B?rspqt B! A!|bcde,bcde,abe,ambe,ambe,amebd
A=dbe A! n@- A=db m@- A!|dbe,dbe,dbe,db
A=dbaec A! m@0 B%qrs B%qs B! n@- B~ n@3 n@1|dbaec,mdbaec,mdbaecqs,mdbaecqs,mdbaec,mdbnaec,mndbaec
A=ade A! A=caedb m@1 B=rsq B! B~ m@- A=bcd A!|ade,amde,amdersq,amde,ade,bcd
A=adb A! A=aeb A! n@7 A=acde m@3 m@- A=b B=- A! B!|adb,aeb,aebn,aebmn,aebn,bn,bn
A=_ A! A=cbd n@- n@6 n@3 B%pstrq A! n@2 B!|_,_,n,n,ncbd,cbnd,cbndpstrq
A=abed A! A=deac A=abcde A=dbec A=acde A!|abed,acde
A=eacd A! B=pqs A=cdeb A=ecd A=bc n@8 n@- B! A! n@3|eacd,eacdn,eacd,eacdpqs,bcpqs,bcpnqs
A=bcde A! n@0 A=abcde n@1 n@7 B%qst B! B%pr B~ n@0 A!|bcde,nbcde,bncde,bcden,bcdenqst,bcden,nbcde,nabcde
A=ac A! A=ea n@- n@- A! B=ps B! n@5 B=rt A=edca n@- A! B!|ac,ac,ac,ea,eaps,eapsn,eaps,edcaps,edcart
A=ecb A! m@0 B=sqt/_ B! B=p/rs B!|ecb,mecb,mecbsqt,mecbprs
A=abde A! B?qst m@0 m@5 B! m@- B%trqp A=bde B~ A!|abde,mabde,abdem,abdem,abde,abde,bde
A%b A! m@- A%a A! A%edca A%bdc A!|b,b,a,bdc
A%eacb A! n@2 B=rt m@2 n@- n@1 B!|eacb,eancb,eamncb,eamcb,enamcb,enamcbrt
A%abcde A! B=pqst B=prst A%ced B! n@4 B=ptq B=rtp B=rtqp B! A%bce A!|abcde,abcdeprst,abcdneprst,abcdnertqp,bcenrtqp
A=bad A! A=bde B%pqst A=bcd A=abcde B! B%sqrp B! A!|bad,badpqst,badsqrp,abcdsqrpe
A=abce A! A=aebd m@1 A=abe a@2 B=rp B! B=rq A! B!|abce,ambce,mbace,mbacerp,mbaerp,mbaerq
A=ae A! A=badc B=rst/_ A! n@- B?sr B!|ae,badc,badc,badc
A=ade A! A=aedc A=abdc n@- A=ac n@- A! B=q/rs n@- B! B=pq/_ B!|ade,ade,ade,ac,ac,acqrs,acpq
A=cd A! A=dbc m@1 B=ptsq/_ n@2 B! A!|cd,cmd,cmnd,cmndptsq,mndptsqbc
A=bacde A! A=dabe A=bce A! B=pqs/t m@8 m@6 A=cebad A! A=aceb A! B!|bacde,bce,bcem,bcem,cembad,maceb,macebpqst
A%cde A! A%abd A%bcde B=pqr B! m@- B=s n@1 A%abcde m@- B! A!|cde,cdepqr,cdepqr,cndepqr,cndepqr,cndes,anbcsde
A=baec A! A=abde n@0 B=rp n@7 B! A!|baec,nbaec,baecn,baecnrp,abdenrp
A=deca A! A=dbea m@8 n@5 B=pqs m@2 B! A!|deca,decam,decamn,demcan,demcanpqs,dbemanpqs
A=abce A! B%prst B! A=dbec n@7 B%pqrs B! A!|abce,abceprst,abceprsnt,abcepqrns,dbepqrnsc
A=cde A! B=- B! B=_/pr B! A=abcd n@5 A!|cde,cde,cdepr,cdeprn,abcdprn
A=abcde A! B=_/pt B! n@0|abcde,abcdept,nabcdept
A=abce A! B=pqst n@5 B! A=ade A!|abce,abcen,abcenpqst,adenpqst
A=cbda A! A=cde A! B=st B! m@6 m@5 B=pqr B!|cbda,cde,cdest,cdestm,cdestm,cdempqr
A=bcde A! A=abde B=psr B! n@7 A!|bcde,bcdepsr,bcdepsrn,abdepsrn
A=abde A! B=pt m@3 m@5 A=ecbad n@6 B?trqsp B! A!|abde,abdme,abdem,abdemn,abdemn,emncbad
A=bce A! A=ebac m@5 e> n@- B%qrp B! A!|bce,bcem,bcm,bcm,bcmqrp,mqrpbac
A=bde A! n@6 A=abcd B%pqrs B! A!|bde,bden,bdenpqrs,abcdnpqrs
A%adb A! B=pst m@- A%abce A! B!|adb,adb,abce,abcepst
A=ae A! A=edc A! n@7 n@-|ae,edc,edcn,edc
A=dbac A! A=bead A! A=bade m@8 B=sptrq B! m@- n@6 n@1 B~ A!|dbac,bead,beadm,beadmsptrq,beadsptrq,beadspntrq,bneadsptrq,bnead,bnade
A=cbd A! A=abd m@1 B%pqt m@2 B! A!|cbd,cmbd,cbmd,cbmdpqt,abmdpqt
A=dab A! m@3 m@2 B=pq/rst m@8 B=rq/pst B! A=cbe A!|dab,dabm,damb,dabm,dabmrqpst,cbmrqpste
A=bde A! A=abce B%sr A=be B! A!|bde,bdesr,besr
A=decb A! B%spr B! A=ac B%tsqp B! A! A=bcde A!|decb,decbspr,decbtsqp,actsqp,bctsqpde
A=daecb A! B%pqs B!|daecb,daecbpqs
A=dcaeb A! m@3 m@6 m@3 A=c B%ptrsq A! A=aedcb B! A!|dcaeb,dcameb,dcaebm,dcameb,cm,cmptrsq,aedcmptrsqb
A=acbe A! m@3 A=eca A=acde A=abcd A=acde A! A=ea A!|acbe,acbme,acmde,mea
A=ac A! A=cd m@0 m@1 m@3 A! n@- n@3 A=bde A!|ac,mac,amc,acm,cmd,cmd,cmdn,mbdne
A=abd A! B%rst B! n@0 A=bd A!|abd,abdrst,nabdrst,nbdrst
A%cdbe A! n@- A%ce B=qst A! B!|cdbe,cdbe,ce,ceqst
A%abc A! n@6 m@1 A%ade m@- A!|abc,abcn,ambcn,abcn,aden
A%cea A! n@6 A%bce m@0 m@1 c> A!|cea,cean,mcean,cmean,mean,mcen
A=dbac A! A=cea m@- B=pqrst/_ m@5 A=bd A=abce B! B=qr/tp B! A!|dbac,dbac,dbacm,dbacmpqrst,dbacmqrtp,abcmqrtpe
A=abde A! m@2 B=qrs n@- B=rstqp m@5 m@8 A=abcde A! B!|abde,abmde,abmde,abdem,abdem,abcdem,abcdemrstqp
A%cd A! m@4 m@- A%eda n@0 B%qrs B%pqst A! n@5 B!|cd,cdm,cd,ncd,neda,edan,edanpqst
A=acde A! A=acd A! A=ace A! A=a a@0 A!|acde,acd,ace,ace,a
A%dec A! A%bd m@5 n@1 n@3 m@1 n@5 A! A%bead A!|dec,decm,dnecm,decnm,dmecn,dmecn,bmdn,bmenad
A=beca A! m@6 B=pqrst B=tsprq n@0 B!|beca,becam,nbecam,nbecamtsprq
A=cd A! B=pqrst A=ed B! B=pqst A! B!|cd,cdpqrst,edpqrst,edpqst
A%bd A! A%baedc B=qrt b@7 B! A%abcde B=- n@1 A! B!|bd,db,dbqrt,dnbqrt,bnaqrtcde,bnacde
A=eadc A! B=qr A=da n@2 B! m@3 B=spq A! A=abce A! m@8 B!|eadc,eandc,eandcqr,eanmdcqr,nmdqra,nmqrabce,nqrabcem,nspqabcem
A%cda A! B=- A%ade A! B! A%dbca B=qpt/_ B=sp/r A! B!|cda,ade,ade,dbca,dbcaspr
A=bca A! B=pqrt B! n@- B=tsq r@7 n@0 m@4 m@3 B=q A=cbae A=bad A! B!|bca,bcapqrt,bcapqrt,bcapqtr,nbcapqtr,nbcampqtr,nbcmapqtr,nbmapqtrd,nbmaqd
A=cade A! B=pqrs A=bcde A! B! A=a A=acd B=psq A! A=eadb A! B!|cade,bcde,bcdepqrs,acdpqrs,eadpqrsb,eadpsbq
A%aebd A! B%pq B! A%c m@- B%srp B~ A! n@5|aebd,aebdpq,aebdpq,aebd,c,cn
A=ced A! B=ptsr B! B=pst n@4 B=qtp n@0 B! B=qst B!|ced,cedptsr,cedpntsr,ncedptsr,ncedqtp,ncedqst
A=abde A! A=ec A=cde A! m@3 A=cde B=- B! B=pqrst B=stpr c> m@- B! A!|abde,cde,cdem,cdem,dem,de,destpr,destpr
A=bcde A! A=cae m@- B=_/t B! A! m@4|bcde,bcde,bcdet,caet,caetm
A=acd A! B=pqrst n@3 B! A=abc A=abcde A!|acd,acdn,acdnpqrst,abcdnpqrste
A=dceb A! m@6 B=p/qrt m@0 m@1 B! n@1 B~ A=bc A!|dceb,dcebm,mdceb,dmceb,dmcebpqrt,dnmcebpqrt,dnmceb,nmbc
A%ba A! A%acde B=rqt/_ B! A%eac m@- m@- A! m@5|ba,barqt,barqt,barqt,earqtc,earqtmc
A%abc A! A%abcde A!|abc,abcde
A=abcde A! m@0 A=ab m@0 A! n@5 n@3|abcde,mabcde,mabcde,mab,mabn,mabn
A=edbac A! m@8 B%qp B! A=de B%sqrt B! A!|edbac,edbacm,edbacmqp,edbacmsqrt,dmsqrte
A%bd A! B%qrst B! B%spqr A%bea A! t> B!|bd,bdqrst,beqrsta,beqrsa,bespqa
A=bcdea A! A=bac m@4 b@1 B=qr/st b@7 B! A!|bcdea,bcdema,cbdema,cdemab,cdemabqrst,mabqrstc
A=beadc A! B=q/st B=q/rst A=acde m@3 B! A!|beadc,beamdc,beamdcqrst,amcqrstde
A=deca A! m@2 m@3 B%rpsq m@7 B! A=abce A! B%pqrt B!|deca,demca,decma,decam,decamrpsq,amrpsqbce,ampqrtbce
A%bc A! n@- n@- A%bed B%pqrst A%bcd c@0 B! A!|bc,bc,bc,cb,cbpqrst,cbpqrstd
A=abecd A! n@5 B=tsq/r B! n@2 m@3|abecd,abecdn,abecdntsqr,abnecdtsqr,abnmecdtsqr
A%ebda A! m@2 n@7 m@3 A%edc A! n@2 B%pqs A%ace n@6 B! A!|ebda,ebmda,ebmdan,ebdman,edcmn,edncm,edcmn,edcmnpqs,acemnpqs
A=dcb A! B=pqrs B! n@3|dcb,dcbpqrs,dcbnpqrs
A=cebda A! A=bcde e@2 A! A=abc A!|cebda,cbeda,bcde,abc
A=deac A! m@6 n@0 A=ec A=dce A! A=ea m@2 A!|deac,deacm,ndeacm,ndcme,ndmce,nmea
A=abd A! B=rt A=abcde B! m@- B=- A=ba B=trqp B~ b@3 A!|abd,abdrt,abdrt,abd,adb,ba
A=abc A! B%qrs A=a A! A=bd B! A!|abc,a,aqrs,qrsbd
A%dcbae A! m@5 m@- n@3 A%abcd B%trsq n@5 A! B!|dcbae,dcbaem,dcbae,dcbnae,dcbaen,abcdn,abcdntrsq
A=abd A! A=badce B%qprs B! A!|abd,abdqprs,badqprsce
A=bde A! A=bad B=qsp B! A!|bde,bdeqsp,badqsp
A%bce A! B=pqrt B=sqp B! n@- n@8 n@1 A%abde A!|bce,bcesqp,bcesqp,bcesqpn,bncesqp,anbdsqpe
A=abde A! A=a B%rs A! B%qrs A=ace B! A!|abde,a,aqrs,aqrsce
A%bcde A! B?pqst B?pqrst B=tpqs A%cade m@5 n@8 A! B!|bcde,bcdem,bcdemn,cademn,cademntpqs
A=bca A! A=abde m@1 c@1 A!|bca,bmca,bcma,mabde
A%ecda A! n@5 B%sp A%de B! B%pq m@6 B! A!|ecda,ecdan,ecdansp,ecdansmp,ecdanpmq,denpmq
A=abcde A! B%rtqs m@4 B%prs n@0 B!|abcde,abcdme,nabcdme,nabcdmeprs
A=ae A! A=cde a@8 B%_ A=ce A! B!|ae,ea,ce,ce
A=abcde A! B=t A=abcde A! B=rs m@8 m@5 A=bce m@2 n@- c> B! A!|abcde,abcde,abcdem,abcdem,abmcde,abmcde,abmde,abmders,bmers
A=eabc A! n@2 n@7 B=qt B! A=abc A!|eabc,eanbc,eabcn,eabcnqt,abcnqt
A=acde A! B%pqst A=badec m@- A=abce B%spqr c@3 B%pqrst A! B!|acde,acde,adec,aebc,aebcpqrst
A=aeb A! B=tsr B=r A=deab A! B!|aeb,deab,deabr
A%abce A! A%abcde m@0 A! A%ceba n@2 A! A%da A%ab A!|abce,mabce,mabcde,manbcde,mcneba,manb
A%abc A! B%pqt A%bad n@8 m@- B! A!|abc,abcn,abcn,abcnpqt,badnpqt
A=dec A! B=p A=ecbd B! B=pqrst B?rtqs B! n@6 m@- B?pqrt A! B!|dec,decp,dec,decn,decn,ecnbd,ecnbd
A=dbeac A! n@0 A=be A!|dbeac,ndbeac,nbe
A=adebc A! B%qrps B! A=bda n@- B%prtqs s> B! A!|adebc,adebcqrps,adebcqrps,adebcqrp,adebcprts,bprtsda
A=abcde A! B%sqp n@4 m@- B! B%rq B!|abcde,abcdne,abcdne,abcdnesqp,abcdnerq
A=bcde A! B=prsqt B! n@1 B~ m@-|bcde,bcdeprsqt,bncdeprsqt,bncde,bncde
A=bde A! A=abcd A=cbeda n@3 B=qrst/_ B! A!|bde,bden,bdenqrst,cbenqrstda
A%abcde A! B=_/trs B=pqr/st n@- n@0 B! B~ A%adbec A!|abcde,abcde,nabcde,nabcdepqrst,nabcde,nadbec
A%ace A! m@8 m@- A%bce A! m@0 B=qr/t B=q/_ B=prs/t B! B=- B!|ace,acem,ace,bce,mbce,mbceprst,mbce
A%dcabe A! n@8 B=t/s m@6 m@8 A%ae A! B!|dcabe,dcaben,dcabenm,dcabenm,aenm,aenmts
A=abcd A! B=rst A=abedc A! m@1 A=bcaed A! B!|abcd,abedc,ambedc,mbcaed,mbcaedrst
A%dbc A! n@8 A%cabd A!|dbc,dbcn,cabnd
A=cde A! B=tqr A=abcde B! B=pqt B~ A=ae A! A=abc e@3 A!|cde,cdetqr,cde,ae,ae,abc
A=edabc A! B%q m@4 B! A=dacb m@7 B%qrst B! e@0 A!|edabc,edabmc,edabmcq,edabcqm,edabcqmrst,edabcqmrst,dacqmrstb
A%ace A! B=qts B! B=qrs m@6 B=rq B!|ace,aceqts,aceqtsm,acerqm
A%ace A! A%ce B%pqrt A%bcd B! n@7 n@3 A!|ace,acepqrt,acepqrtn,acenpqrt,bcdnpqrt
A=cb A! B=_/tsp m@4 B! A=bcde B~ n@5 A!|cb,cbm,cbmtsp,cbm,cbmn,bmncde
A=debac A! A=acde A=bcd B=qrst n@0 m@6 A! A=abcd B! A!|debac,ndebac,ndebacm,nbcmd,nbcmdqrst,nabcmdqrst
A=bcea A! m@1 m@2 A=abc A!|bcea,bmcea,bcmea,mabc
A=acde A! A=cde c@6 A=acb A! A=abcd B=srqpt B=qtrp B! B=pqst B! A!|acde,adec,acb,acbqtrp,acbpqst,abpqstcd
A=abcde A! A=be A=edb m@- A! A=cabd e@3 A! n@5 m@5|abcde,abcde,edb,dbe,cabd,cabdn,cabdnm
A=abd A! m@4 m@2 n@5 A=bcd A!|abd,abdm,abmd,abmdn,bmcdn
A=adceb A! A=bd B=s/qr B! A! n@4|adceb,adcebsqr,bsqrd,bsqrnd
A=bcde A! A=bce m@7 n@1 B=stqr/_ B! n@3 B=s/_ B=_/qt B! A!|bcde,bcdem,bncdem,bncdemstqr,bcdnemstqr,bcdnemqt,bcnemqt
A=acde A! B=rs m@- B?qt B! A=acebd n@0 A! A=abcde A!|acde,acde,acde,nacde,nacebd,nabcde
A=acde A! A=bc B=_/qsrtp m@0 A! A=bce A! B! m@4 A=c A! B=sq/pt B!|acde,macde,mbc,mbce,mbceqsrtp,bceqmsrtp,cqmsrtp,cmpsqt
A=dbe A! n@8 A=cde n@3 n@2 A!|dbe,dben,dben,dbne,cdne
A%abc A! B=rst B! B=pst m@- B=qrst m@4 m@7 n@3 B!|abc,abcrst,abcrst,abcrmst,abcrstm,abcnrstm,abcnqrstm
A=dbe A! m@- B=rsq/_ B! A=bdc A! n@3|dbe,dbe,dbersq,brsqdc,brsnqdc
A=abce A! A=abd A! n@- B%p A=bde m@7 B! A!|abce,abd,abd,abdm,abdmp,bdmpe
A%bde A! A%abcde n@7 A%ebd n@2 A!|bde,bden,bdne,ebnd
A=dabc A! B=rqst B! A=b A! A=abde B=tr A! B!|dabc,dabcrqst,brqst,abrqstde,abtder
A%bcde A! B=tsprq A%eb n@6 A! B=t A%dbce B! A!|bcde,bcden,ebn,ebnt,dbntce
A=dec A! m@- n@1 B?rst n@- n@8 n@4 n@- n@2 m@3 B!|dec,dec,dnec,dec,decn,decn,dec,denc,denmc,denmc
A%aecd A! A%ce A! n@3 n@- m@3 A%dbca A! A%ebc n@4 A!|aecd,ce,cen,ce,cem,dbmca,dbmcna,ebmcn
A=bcde A! A=bcde A! n@6 B=qrp A=abcde A! A=e e> n@2 B! A!|bcde,bcde,bcden,abcden,abcdn,abncd,abncdqrp,nqrp
A=acd A! A=abcde n@8 m@6 A!|acd,acdn,acdnm,abcdnme
A%ecab A! B=pstr m@3 B=qrs B! B=rtps B=rst A%acd A%be B! m@- A!|ecab,ecamb,ecambqrs,ecambrst,ecabrst,berst
A%dac A! B=_/prs A%acd n@1 m@8 n@8 B! A!|dac,dnac,dnacm,dacmn,dacmnprs,acdmnprs
A=caebd A! m@7 m@7 n@8 A=bde m@0 B%q A! A=bce n@- A! B!|caebd,caebdm,caebdm,caebdmn,mcaebdn,mbdne,mbde,mbce,mbceq
A=deba A! m@- B%rpt B! B~ A=bea A=dceab m@0 A!|deba,deba,debarpt,deba,mdeba,mdceab
A=ab A! A=abde A! B%pq B%r m@2 A=eb A! B!|ab,abde,abmde,meb,mebr
A=baec A! n@3 m@- n@- m@1|baec,baenc,baenc,baec,bmaec
A=abe A! B=rs B! A=cdba n@7 A! B~|abe,abers,abersn,cdbrsna,cdbna
A=ebac A! B%srtq A=bcde A=abcde A! B! B%tqspr B! B%rt m@3 B!|ebac,abcde,abcdesrtq,abcdetqspr,abcmdetqspr,abcmdert
A=adbe A! n@4 B=pqrs A=ade A! B!|adbe,adben,aden,adenpqrs
A=aced A! B=trqp A=bcd A! B!|aced,bcd,bcdtrqp
A=cbd A! m@1 n@6 A=ecad m@8 d> B=p/qs B=_/tqp A=aebd A=eabd A! B!|cbd,cmbd,cmbdn,cbdnm,cbnm,eabnm,eabnmtqp
A=ac A! A=cbd m@6 A! m@- B=ptrs/q B=_/qrt B!|ac,acm,cmbd,cbd,cbdqrt
A%ad A! B%psrq B! m@8 A%abcde B%prsqt n@- s> m@4 A! B!|ad,adpsrq,adpsrqm,adpsrqm,adprqm,adprmq,abprmqcde,abpsmqcdet
A=bce A! n@8 B=pqs A=e B! A!|bce,bcen,bcenpqs,enpqs
A=acd A! B=pqrst A=acde A! A=cbda n@- n@6 m@8 m@4 A! B!|acd,acde,acde,acden,acdenm,acdemn,cbdmna,cbdmnapqrst
A=dba A! A=abce B=qr A! B=pqrst A=abce A! B!|dba,abce,abce,abcepqrst
A=abcd A! m@- m@4 A=abc n@5 A!|abcd,abcd,abcdm,abcdmn,abcmn
A=bcde A! B=str/_ A=ecbd B! B=q/s B=t/rqsp B~ d@4 A!|bcde,bcdestr,bcde,bced,ecbd
A%bcd A! A%ceab n@5 n@- m@1 B=tsqr A! B!|bcd,bcdn,bcd,bmcd,cmeab,cmeabtsqr
A=ceda A! B=prs m@3 B! B=qr n@- m@3 A=bec m@5 A=abe B~ A!|ceda,cedma,cedmaprs,cedmaprs,cedmaprs,cedapmrs,cedam,ambe
A%abe A! m@1 A%bacd A! A%abe n@3 B?pqr B! c> A!|abe,ambe,bmacd,bmancd,bmancd,bmand,ambn
A=bcd A! m@6 A=acde A!|bcd,bcdm,acdme
A=bcd A! m@- A=abce A=bcd A!|bcd,bcd,bcd
A%bcde A! A%acd A! m@5 A%ca m@6 A!|bcde,acd,acdm,acdm,cam
A%deca A! B=- m@6 n@0 B!|deca,decam,ndecam,ndecam
A=ade A! A=ceda B=q m@2 A! A=abcde A! A=cde m@- B! A!|ade,adme,mceda,mabcde,abcde,abcdeq,cdeq
A%bdca A! B?rpts B! B=pqt B=prqt B!|bdca,bdca,bdcaprqt
A=dbcea A! m@4 B=p/rt A=dce A! B!|dbcea,dbcema,dcem,dcemprt
A=abcde A! A=bce m@- m@6 n@6 A!|abcde,abcde,abcdem,abcdemn,bcemn
A=cd A! A=e A! B=rp/q m@3 m@2 A=ace A=dba A! B!|cd,e,em,em,mdba,mdbarpq
A=ae A! n@- B=spt n@3 B! B=qs B!|ae,ae,aen,aenspt,aenqs
A%cde A! m@3 n@0 B=_/psq m@5 A%aecd B! A!|cde,cdem,ncdem,ncdem,ncdempsq,naecmpsqd
A=cda A! B?qrs B!|cda,cda
A=eb A! A=abde n@1 A! A=de A!|eb,enb,nabde,nde
A=bacde A! B=prt n@0 n@2 A=abde m@0 n@6 B! m@2 A!|bacde,nbacde,bancde,mbancde,mbacden,mbacdenprt,bamcdenprt,ambdenprt
A=abcde A! m@0 n@3 A=dba A! n@5|abcde,mabcde,mabncde,mndba,mdban
A=dca A! A=abe A! A=cdb B=_/ps B! m@3 A=decb A!|dca,abe,abeps,abemps,dempscb
A=ace A! A=abec n@1 n@8 A! B=pqrst B=qtsr n@2 B!|ace,ance,acen,abenc,abnec,abnecqtsr
A=abcd A! A=bde m@3 A! B%qpr B!|abcd,abcmd,bmde,bmdeqpr
A=c A! m@- n@0 B=r/ts B! A=bcde n@5 A=abc B=p/rts A! B!|c,c,nc,ncrts,crtsn,abcrtsn,abcrtsnp
A=bcd A! A=abdce A=bc A=bcde B=rsqt m@- m@0 B! m@6 A!|bcd,bcd,mbcd,mbcdrsqt,bcdrsqmt,bcdrsqmte
A=cbd A! B=_/pqrst A=abcde B! B=s/tp m@- q@3 B! A=ecab B=q/tpr A! B!|cbd,cbdpqrst,cbdpqrst,cbdqprst,cbdtsp,ecabtsp,ecabtpqr
A=cde A! n@7 n@0|cde,cden,ncde
A%bcde A! B=rqsp A%abcd d@4 B! A!|bcde,bced,bcedrqsp,abdcrqsp
A=ecbd A! B=trs B=stpr B=qt B=tp A=dab A! B!|ecbd,dab,dabtp
A=dea A! A=adcbe B%pqrst n@0 m@0 B! A!|dea,ndea,mndea,mndeapqrst,mnapqrstdcbe
A=be A! n@8 m@4 A=ceabd A=badc B=- A! m@4 B!|be,ben,benm,bnmadc,bnadmc,bnadmc
A=dacb A! B=stqr B! A=acb B=- B! B=qr B! A!|dacb,dacbstqr,dacb,dacbqr,acbqr
A=de A! A=ab A! B%spt B%qt n@6 n@5 n@6 n@1 B!|de,ab,abn,abn,abn,anb,anbqt
A=bcde A! B=- B! m@1 B=s/rp B! B=pq/st B! A=abde B=s/pq B! A!|bcde,bcde,bmcde,bmcdesrp,bmcdepqst,bmcdespq,abmdespq
A=bde A! n@- m@2 m@2 n@0 A=abcde A!|bde,bde,bdme,bdme,nbdme,nabcdme
A=d A! A=dbae n@8 A! B=qp/t n@2 B!|d,dn,dnbae,dbnae,dbnaeqpt
A=abde A! A=b n@4 B?rs A=abce B! A!|abde,abden,abden,abcen
A=cdb A! m@- B=ptq A=de B! A! n@3 B~ m@8|cdb,cdb,cdbptq,dptqe,dptnqe,dne,dnem
A=abce A! n@1 n@5 B%prt B!|abce,anbce,abcen,abcenprt
A=beca A! n@8 B%pstqr B%rst B%pqt n@7 A=ade A! A=abcde B%rst A! B!|beca,becan,becan,ande,anbcde,anbcderst
A=bce A! B%qpst m@7 A=acd A=cde B%pqrst A=abde A! B! A=acde m@7 A!|bce,bcem,abdem,abdempqrst,abdepqrmst,acdepqrmst
A=bd A! A=abcde A=bd A! B=pqr B=st A=eca A! B!|bd,bd,eca,ecast
A=ac A! B=pqr A=de A! B! A=bc A!|ac,de,depqr,pqrbc
A=bcde A! n@- A=ce B%st A! B! A=aeb m@1 B~ n@2 A=ace A=abcde A!|bcde,bcde,ce,cest,cmest,cme,cmne,abcmnde
A=cedab A! B=qr A=_ A=adebc m@- A! A=abde A=c m@8 B! A!|cedab,cedab,adebc,adebcm,adebcmqr,cmqr
A=acde A! A=e A=abde A=caed m@8 n@8 m@1 n@2 A!|acde,acdem,acdemn,amcden,amncde,mncaed
A=edbac A! A=abcde n@7 B?qr A! m@5 B!|edbac,edbacn,abcnde,abcndme,abcndme
A=cd A! B%qrpt A=ce A! n@6 B%pqrt B!|cd,ce,cen,cenpqrt
A=abde A! B=- A=daec A! n@4 n@7 A=acde A=bcda B! A!|abde,daec,daecn,daecn,daecn,bcnda
A=de A! B=qtp B! B=tps B?psrq A=ade B! A!|de,deqtp,de,ade
A=bde A! A=deac A! B%pqrt m@5 B! B%rpqs B!|bde,deac,deacm,deacmpqrt,deacmrpqs
A%bad A! B%pq A%acdb A! B! m@8|bad,acdb,acdbpq,acdbpqm
A=abcde A! B%tpqr m@- A=cdba n@1 B%pqst A! B!|abcde,abcde,anbcde,ncdba,ncdbapqst
A=acde A! B=qs/_ B! A=dce m@2 B=qpt/s B! A!|acde,acdeqs,acmdeqs,acmdeqpts,mdceqpts
A%abcd A! B=pqst B=s m@- m@0 A%ec m@0 B! c@4 A!|abcd,abcd,mabcd,mabcd,mabcds,mabdcs,mecs
A=beacd A! A=bd B=prs A! n@- B!|beacd,bd,bd,bdprs
A=dbac A! B%pqrt n@2 A=abd A=abcde d> B! A!|dbac,dbnac,bnac,bnacpqrt,nabcpqrtde
A=adcb A! m@5 n@- n@5 n@7 B?prst B%tqps A=ad n@1 A! B!|adcb,adcbm,adcbm,adcbmn,adcbmn,andcbm,andm,andmtqps
A%bdce A! B%qrst n@8 B! n@3 A%acde B%strqp A%ad A! B!|bdce,bdcen,bdcenqrst,bdcneqrst,adnqrst,adnstrqp
A=bcd A! A=eabc n@8 A!|bcd,bcdn,eabcn
A=cead A! m@1 B%srt m@1 n@4 B!|cead,cmead,cmead,cmeand,cmeandsrt
A=abcde A! n@- A=ade B=- n@0 A! B!|abcde,abcde,nabcde,nade,nade
A%cd A! B=pqrst A%ace A! A%ebdc B! A! B=pqs B!|cd,ace,acepqrst,ebdpqrstc,ebdpqsc
A=abcd A! n@2 B=tpq n@6 A=adb A=abc A! m@0 B!|abcd,abncd,abcdn,abcn,mabcn,mabcntpq
A=abcde A! A=bcd n@- n@4 m@4 A!|abcde,abcde,abcdne,abcdmne,bcdmn
A%adbc A! B=pqs/_ B! B~ m@5 n@2 A%abd c@8 A!|adbc,adbcpqs,adbc,adbcm,adnbcm,adnbmc,abndm
A=abcde A! A=badc A=aec m@3 A=eda A!|abcde,abcmde,meda
A=acd A! m@1 B?rs B! A=ca n@7 n@5 c@0 A!|acd,amcd,amcd,amcdn,amcdn,camdn,cmna
A=bcd A! A=ade B%st B! A=cde A! B%sqpt s> A=abce A! B!|bcd,bcdst,cdste,cdte,abcte,abcqept
A%acde A! A%edcab A%abcde B%qrst B%pqrt A! m@- m@4 m@6 B!|acde,abcde,abcde,abcdme,abcdem,abcdempqrt
A=cab A! A=cbeda A=bd B%pqrt B! n@- a@0 B%qrt B! B%sqtpr B! A!|cab,cabpqrt,cabpqrt,acbpqrt,acbqrt,acbsqtpr,bsqtprd
A=ade A! n@5 B=qt/p B! n@- B=qts/_ n@7 B~|ade,aden,adenqtp,adeqtp,adeqtpn,aden
A=ea A! B%prst B%qst A=ced B! m@8 n@2 A!|ea,eaqst,eaqstm,eanqstm,cenqstmd
A=ab A! B=pqr/st B=p/st B! B=rt/_ m@- A=abe A! B!|ab,abpst,abpst,abpste,abert
A=e A! B=prst B=pst A=abcde A! A=eb B=pqrst A! B! B=rtspq A=abe B! A!|e,abcde,eb,ebpqrst,ebrtspq,abrtspqe
A=eac A! B=ptrs/_ B=ptqs/r B=stp/_ B! A=ecbad n@0 B?pqt B! A!|eac,eacstp,neacstp,neac,necbad
A=abcde A! m@1 m@3 n@8 n@4 m@- m@-|abcde,ambcde,abcmde,abcmden,abcmnde,abcnde,abcnde
A=cbae A! B=- A=bd m@3 B! B=q/rst A! B!|cbae,cbame,cbame,bmd,bmdqrst
A=abcd A! n@2 m@1 A=dc B?tr n@- n@2 m@4 m@3 A=ab A! B!|abcd,abncd,ambncd,ambcd,amnbcd,anbcmd,anbmcd,anbm,anbm
A=cea A! n@- B=qstp A=abc B! A!|cea,cea,ceaqstp,aqstpbc
A=abc A! A=abde A! m@- n@6 n@7 A=bcd e> m@6 A=abcde B=s A! B!|abc,abde,abde,abden,abden,abdn,abdnm,abcdnm,abcdnms
A=eabcd A! B=pqst m@- A=cbde A=acde B! A!|eabcd,eabcd,eabcdpqst,acdpqste
A=abcd A! n@8 A=acde A! A=dec A!|abcd,abcdn,acdne,dnec
A=ad A! m@- m@- m@- m@5 A=ace n@6 B=qrst B! A!|ad,ad,ad,ad,adm,admn,admnqrst,amnqrstce
A=deba A! A=dacb B=rst n@8 B! B=spqr n@5 B! m@4 B=rst b@3 B! A!|deba,deban,debanrst,debarnst,debanspqr,debamnspqr,deabmnspqr,deabmnrst,damnrstcb
A%cdeba A! A%ade B=tp n@1 A! B!|cdeba,cndeba,ande,andetp
A%bdae A! m@3 n@- B?q B%sqt B!|bdae,bdame,bdame,bdamesqt
A=ad A! A=adeb B=pqrt A! n@- B!|ad,adeb,adeb,adebpqrt
A%bac A! n@5 A%abcde A%cba n@1 m@0 A%aedcb m@5 n@- a@3 B=trsq m@- B! A!|bac,bacn,bnac,mbnac,bnacm,bacm,bcma,bca,bcatrsq,adetrsqcb
A%aec A! B=qst m@8 B! B=pqrst B! A%abcde n@0 B~ A!|aec,aecm,aecmqst,aecmpqrst,naecmpqrst,naecm,nabcmde
A=be A! n@5 A=eba A=de A=abc A=abcde B=_/r A=bd B! n@- A!|be,ben,benr,ber,brd
A=adceb A! n@4 A=de c@4 m@7 m@3 A!|adceb,adcenb,adencb,adencbm,ademncb,demn
A%acd A! m@1 n@0 n@- A%eabcd c> A!|acd,amcd,namcd,amcd,amd,embcd
A=bcd A! B=_/stpq m@6 m@4 A=acde B! A!|bcd,bcdm,bcdm,bcdmstpq,acdmstpqe
A=dbac A! m@0 A=aceb A! B=- n@4 A=ecabd B=_/pqr A! B!|dbac,mdbac,maceb,macenb,mencabd,mencabdpqr
A%abce A! m@5 A%acde a@3 A%bcde A! B=qr/s n@2 B! A%eba B=pqr/st A! B!|abce,abcem,bceam,cdebm,cdnebm,cdnebmqrs,banemqrs,banempqrst
A=abcd A! A=bca A! A=ec n@0 A!|abcd,bca,nbca,nec
A%baedc A! B%trp m@3 A%bd B%tpr A! B!|baedc,baemdc,bdm,bdmtpr
A=bde A! B=tps B=- n@2 A=acd n@8 A=bdac A! B!|bde,bdne,bden,bdnac,bdnac
A=deab A! B=qsp A=ecb m@4 m@- B! B=pt B~ A!|deab,deabm,deab,deabqsp,deab,ecb
A=acd A! A=acd A! A=bec n@3 d@0 n@- n@5 A=abcde A!|acd,acd,acdn,dacn,dac,dacn,dabcne
A=ecba A! m@0 m@1 m@1 A=cb A!|ecba,mecba,emcba,emcba,mcb
A%abe A! B=r/q B! B=p/qts A%dbac n@6 A! B!|abe,aberq,aberqn,dbarqnc,dbaqncpts
A%eb A! m@- A%ca A! B=s/rqt m@- B! B=qrs/t B!|eb,eb,ca,ca,casrqt,caqrst
A=cbed A! m@8 n@8 B=_/sqp A=ed A! B!|cbed,cbedm,cbedmn,edmn,edmnsqp
A%cbde A! m@5 A%bcde m@8 B%rps A! A%abde B! B%rqst B! A!|cbde,cbdem,cbdem,bcdem,bcdemrps,bcdemrqst,abdemrqst
A%abce A! A%abcde n@- A%ace A!|abce,abce,ace
A%e A! A%bdc A! m@4 B=pqs/_ n@4 B!|e,bdc,bdcm,bdcmn,bdcmnpqs
A%abcde A! A%abcd n@3 n@8 B=_/p A! m@5 B! B=pqr/t B!|abcde,abcnde,abcden,abcdn,abcdnm,abcdnmp,abcdnmpqrt
A%abe A! n@- A%ad n@0 m@3 B=rtsq A! B!|abe,abe,nabe,nabme,nadm,nadmrtsq
A%acde A! m@-|acde,acde
A%bde A! A%ac B=_/rps n@- A%edbc B! A!|bde,bde,bderps,edbrpsc
A=bcd A! A=be B%trqps A! n@- m@3 B!|bcd,be,be,bem,bemtrqps
A=beda A! m@8 B%rqts n@2 B!|beda,bedam,bendam,bendamrqts
A%abe A! A%acebd A! A%acde n@4 B%qst A! B!|abe,acebd,acebnd,acden,acdenqst
A=abcde A! m@4 A=dabce B=p/qrs m@0 A! A=abd m@0 B! A!|abcde,abcdme,mabcde,mdabce,mdabce,mdabcepqrs,mabpqrsd
A=cab A! A=cad B=srq/_ B! B~ A!|cab,cabsrq,cab,cad
A=dabc A! A=acd m@2 B=pstr A=ecdb A=abcde B! A!|dabc,dambc,dambcpstr,ambcpstrde
A=cd A! A=ae A! n@- B%pqs n@2 n@7 B!|cd,ae,ae,aen,aen,aenpqs
A=bcde A! m@6 n@3 n@3 A=bd m@- A!|bcde,bcdem,bcdnem,bcdnem,bcdne,bdn
A%eacd A! m@5 B%rtqs B%rtp n@6 n@2 m@3 A%bde A! B!|eacd,eacdm,eacdmn,eancdm,eanmcd,bdnme,bdnmertp
A=ebc A! A=eab m@1 m@5 m@4 n@6 A! B=st B!|ebc,embc,ebcm,ebcm,ebcmn,eabmn,eabmnst
A=abedc A! m@- A=dea m@8 m@8 B=_/pr B! A=acde B=_/tq c> B! A!|abedc,abedc,abedcm,abedcm,abedcmpr,abedmpr,abedmtq,amtqde
A=cd A! A=bce B%qrp A! B! m@5|cd,bce,bceqrp,bceqrmp
A=bcae A! A=ace A=be n@1 A! A=ae A!|bcae,bncae,bne,nae
A=e A! A=dec A! B=qrtp A=cedba B! A!|e,dec,decqrtp,cqrtpedba
A=db A! A=deac n@7 m@4 B=prst B! A!|db,dbn,dbnm,dbnmprst,dnmprsteac
A=abced A! A=edba n@- A=acd B%qrst B%qrt e@5 B! A!|abced,abced,abcde,abcdeqrt,acdqrt
A=ceab A! A=dceb A! A=cde m@8 B=pr/qt n@6 A! n@3 B!|ceab,dceb,dcebm,dcebmn,cdemn,cdenm,cdenmprqt
A=aec A! m@3 A=ace B=pqr/_ B=qrs/_ B! n@6 A=bce A!|aec,aecm,aecmqrs,aecmqrns,bcmqrnse
A=abd A! n@1 A=abce B%pqrt A! B!|abd,anbd,anbce,anbcepqrt
A=decb A! A=acde B=trp A! B=qs B! n@8 B=pst B?pst B=- A=ce B! A!|decb,acde,acdeqs,acdeqsn,acden,cen
A%ade A! n@7 B=tspqr B! A%abcd A%abd B=qprt B! A!|ade,aden,adentspqr,adenqprt,abdnqprt
A%abcd A! m@- A%abcde A! m@8 A%acde A! n@4 B%qstr B!|abcd,abcd,abcde,abcdem,acdem,acdenm,acdenmqstr
A=bcde A! A=abce m@- m@3 A! A=ae A!|bcde,bcde,bcdme,abcme,ame
A%ae A! m@5 A%abcde B=qptrs B! A!|ae,aem,aemqptrs,abmqptrscde
A%ace A! B=pqrst m@6 B! A%abc A!|ace,acem,acempqrst,abcmpqrst
A=b A! A=d B=pqrst n@4 A! B!|b,bn,nd,ndpqrst
A=abd A! A=bdace n@6 m@- B=qrt B! B=pqrst n@6 A! B!|abd,abdn,abdn,abdnqrt,abdqrtn,bdqrtnace,bdpqrstnace
A=abcd A! A=adeb c@5 A! A=abcd n@- B=pqr/s B=rs/t m@4 B! A!|abcd,abdc,adeb,adeb,adebm,adebmrst,abmrstcd
A=bdae A! A=eac m@4 a> A=adce B=pqt A! B!|bdae,bdaem,bdem,dcem,dcempqt
A=bde A! B?pt m@- A=bcde n@3 B! B~ n@6 m@4 A!|bde,bde,bden,bden,bden,bden,bdenm,bcdenm
A%ae A! n@5 B%pqrst A%ade A! A%acd B! A!|ae,aen,adne,adnepqrst,acndpqrst
A=ace A! n@- m@- A=dab n@0 B%st A! B!|ace,ace,ace,nace,ndab,ndabst
A%abd A! n@5 m@6 A%edc A!|abd,abdn,abdnm,edcnm
A%ae A! A%abcd A! n@- B?pqr m@5 m@6 B!|ae,abcd,abcd,abcdm,abcdm,abcdm
A=abce A! A=acde B=st B! n@3 e@2 b@6 B?rt B?pqt A! B!|abce,abcest,abcnest,abecnst,aecnstb,adecnst,adecn
A=c A! n@- A=deca A! n@2 A=abcd A!|c,c,deca,denca,nabcd
A=cbae A! B%pqs A=cd m@- m@2 B%st B%qrst A! B!|cbae,cbae,cbmae,cmd,cmdqrst
A=edbc A! B%qrst A=abcde A! B%rps B!|edbc,abcde,abcderps
A%bc A! m@8 A%acde m@8 A%ab B?qp m@8 m@6 m@8 B! A!|bc,bcm,bcm,bcm,bcm,bcm,bcm,abm
A%abde A! n@8 B=tqps A%cabed A! n@0 B!|abde,abden,cabend,ncabed,ncabedtqps
A=abde A! n@1 A=dce B%rpst A! n@5 B! A=acb A!|abde,anbde,ndce,dcen,dcenrpst,acnrpstb
A=caebd A! A=c m@0 A=abde B?qst B! e> m@- B=pqrst B! A!|caebd,mcaebd,mcaebd,mcabd,cabd,cabdpqrst,abdpqrste
A=abce A! A=abcde b> n@- B=pst B! A!|abce,ace,ace,acepst,acdepst
A%abcd A! n@6 B=p/qs A%de B=tq/pr B! n@1 A!|abcd,abcdn,abcdntqpr,anbcdtqpr,dnetqpr
A=abcd A! B%pqrts B! n@- A=bd A!|abcd,abcdpqrts,abcdpqrts,bdpqrts
A=ba A! B%prst B! B%rpts B! A=beda B%qs A! B!|ba,baprst,barpts,bedarpts,bedaqs
A=abcd A! B=rqt m@2 A=abde B! A! A=adb A! B=pqrst B! A=abce A!|abcd,abmcd,abmcdrqt,abmdrqte,amdrqtb,amdpqrstb,ampqrstbce
A=bce A! m@8 m@- B%ptsqr A=acbe B%pqrs B%st A! B! n@5|bce,bcem,bce,acbe,acbest,acbesnt
A=ad A! m@8 m@6 m@3 B=_/tr m@- n@- m@7 B!|ad,adm,adm,adm,ad,ad,adm,admtr
A=abce A! B%qrt B! n@7 B%st n@1 n@- n@- B! m@8 m@6|abce,abceqrt,abceqrtn,anbceqrt,abceqrt,abceqrt,abcest,abcestm,abcestm
A=aced A! B%pqst B! A=bdcae n@5 A!|aced,acedpqst,acedpnqst,bdpnqstcae
A=cedb A! m@5 A=cbe c@4 B=r A=dea B=qrst m@8 B! A!|cedb,cedbm,edbmc,edbcm,edbcmqrst,dmqrstea
A=bcde A! n@4 B=ptsqr/_ A=abce n@- B! A! A=caedb A!|bcde,bcden,bcde,bcdeptsqr,abceptsqr,caeptsqrdb
A=acd A! B=qrst B! B=prt A=eb A=ecbd n@1 A=bde B=pqt B~ A=bedc A!|acd,acdqrst,ancdqrst,ancd,nbedc
A=abde A! B=rqp B=pst m@7 B! m@3 A=bcde A!|abde,abdem,abdempst,abdmepst,bcdmepst
A=ade A! B=pr B! n@0 A=ceda A!|ade,adepr,nadepr,nceprda
A%baedc A! B%qt A%de m@- B! n@3 A!|baedc,baedc,baedcqt,baendcqt,denqt
A=cd A! n@0 B=pqr/s A=edab A=baec B! A!|cd,ncd,ncdpqrs,nbaecpqrs
A=abde A! A=c A=abde A! A=b A!|abde,abde,b
A=abd A! A=ade B=pq B=qt n@7 n@2 B! A!|abd,abdn,abnd,abndqt,andqte
A=cde A! A=abd n@8 B=stp/_ m@6 B! A!|cde,cden,cdenm,cdenmstp,abdnmstp
A=abcde A! B%ptqr B%qpr B!|abcde,abcdeqpr
A=d A! B=qrs A=acd B! B=prs n@2 A! A=abcde A! B!|d,dqrs,dqnrs,acdqnrs,abcdqnrse,abcdnprse
A=edab A! n@7 A=abcde A=cebd n@6 A!|edab,edabn,edabn,cebnd
A=da A! B=sqtp B! A=abcd B=tpq B=qrst A! B!|da,dasqtp,asqtpbcd,aqrstbcd
A=cead A! m@4 B=pst n@0 A=de A! B!|cead,ceadm,nceadm,ndme,ndmepst
A=cabe A! A=be B=pr A! B! A=dace n@6 m@- A!|cabe,be,bepr,beprn,beprn,daceprn
A=dcea A! B=_/prst B! B~ A=cbead n@1 A=bce n@3 A!|dcea,dceaprst,dcea,dncea,dcena,bcen
A=be A! B=pq n@- B! m@8 B=rt n@6 B! A=abde n@5 n@- A!|be,be,bepq,bepqm,bepqmn,bemnrt,bemrtn,bemrt,abdemrt
A=bc A! B%qst B! n@3 B?ptrq m@2 B~ n@7 m@- m@-|bc,bcqst,bcqnst,bcmqnst,bcmn,bcmn,bcn,bcn
A=adcbe A! B%sr B! n@3 A=dca B%rqs A! B! B%pq A=_ A! B!|adcbe,adcbesr,adcnbesr,dcnsra,dcnrqas,nrqs,npq
A%acde A! B=p/tqr B! B=pqst/_ m@7 q@3 p> m@0 B!|acde,acdeptqr,acdeptqmr,acdqeptmr,acdqetmr,macdqetr,macdeqst
A=abde A! B=tqrp A=ad m@8 m@5 B=- A! B!|abde,abdem,abdem,adm,adm
A=bcd A! A=cbd A! B=srtpq n@3 B! B~ A=abde A!|bcd,cbd,cbdn,cbdnsrtpq,cbdn,abdne
A=cdb A! n@4 B%pqst m@1 B! m@0 B%qs A=db B%rpqs A! B!|cdb,cdbn,cmdbn,cmdbnpqst,mcdbnpqst,mdbnpqst,mdbnrpqs
A=abce A! A=bcd A! B=pr A=abd B=rsp A! B!|abce,bcd,abd,abdrsp
A=e A! A=acde m@0 A! A=acd B=rs/_ A! B=- A=bd B! B=rps/_ A! B!|e,me,macde,macd,macd,mbd,mbdrps
A=bd A! n@7 m@- n@0 A=bcd B%prq A! B!|bd,bdn,bdn,nbd,nbcd,nbcdprq
A%bcd A! A%cead A! B%rs A%eabc A! B!|bcd,cead,eabc,eabcrs
A=eb A! B%prst A=abd A! B!|eb,abd,abdprst
A%c A! B=tpr A%ad A! A%ec m@- B! A!|c,ad,ad,adtpr,ectpr
A=cadb A! B=_/p A=acde n@2 B! B=pq/s B! A!|cadb,candb,candbp,candbpqs,ancdpqse
A=bce A! B=rps n@- B! B=pqrt m@2 A=bdea B=pqrst B! A!|bce,bce,bcerps,bcmerps,bcmepqrst,bmdepqrsta
A%cbe A! m@7 B%pq A%abde n@4 A! B!|cbe,cbem,cbemn,abdmne,abdmnepq
A=bacd A! B?qr A=eacb n@2 B! A!|bacd,bancd,bancd,eancb
A=cd A! B=- B! B=_/ts A=eadc A! B!|cd,cd,eadc,eadcts
A=abde A! n@6 A=eabcd d> A!|abde,abden,aben,enabcd
A=dbe A! B=prts m@7 A=c n@6 B! B=prs B! B=sprq A! B!|dbe,dbem,dbemn,dbemnprts,dbemnprs,mnprsc,mnscprq
A=ebac A! A=ab n@4 m@0 B%pqtsr A! B!|ebac,ebacn,mebacn,manb,manbpqtsr
A%bd A! B=sqpt/r B! B=pqs/_ B~ m@1 A%abde A!|bd,bdsqptr,bd,bmd,ambde
A=cbe A! n@5 A=bce B%tprq m@- A! A=cde A! B!|cbe,cben,cben,bcen,cden,cdentprq
A=bacd A! m@4 B%qrpst A=bde A! m@- B! B%r B%qrs n@2 n@1 B!|bacd,bacdm,bdme,bde,bdeqrpst,bdneqrpst,bndeqrpst,bndeqrs
A%adbe A! A%dabc B%rs A%abec A! A%d B! A!|adbe,abec,abecrs,drs
A=cbea A! A=abcd A! n@-|cbea,abcd,abcd
A%c A! B=_/s A%bce A! B! A%adeb A!|c,bce,bces,adesb
A=dbae A! A=bcade A! A=dcb B%pqr B! A!|dbae,bcade,bcadepqr,dpqrcb
A%bc A! B=pqrst B=pr A%abcd B! n@3 A!|bc,bcpr,bcpnr,abpnrcd
A=abcd A! A=abc B=_/qtp B! B=q/prs A! B! A=cbead A!|abcd,abcdqtp,abcqtp,abcpqrs,cpqrsbead
A=cde A! A=dab A=abcde m@8 A! A=ce B%rst B! A!|cde,cdem,abcdem,abcdemrst,cemrst
A%cbea A! A%ad m@- m@8 A! B=qst B! n@- A%abcde B=pqtrs A! B!|cbea,cbea,cbeam,adm,admqst,admqst,abmqstcde,abmpqtcders
A=ace A! B%rsqpt m@5 n@- n@- A=cd B%prst A! B%trps B!|ace,acem,acem,acem,cmd,cmdtrps
A%ecd A! A%abcde B=pqt B! A!|ecd,ecdpqt,abcpqtde
A=abce A! A=d B%pqrt B! A! m@2 A=bcde m@7 n@1 A=dac A!|abce,abcepqrt,pqrtd,pqmrtd,pqrtdm,pnqrtdm,pnqrtdmac
A=cde A! m@0 n@0 n@6 A=eda B=pqst n@5 B! A=cead B=rpt m@8 B! A!|cde,mcde,nmcde,mcden,mcden,mcdenpqst,cdenpqstm,cdenrptm,cenrptmad
A=dbc A! A=acde A! B=pqrst n@3 B?qst A=cde d@0 B! A!|dbc,acde,acdne,dacne,dacne,dcne
A=ae A! m@2 B=rt A=ade A! B! B=pqrst A=cde B! A!|ae,aem,adem,ademrt,adempqrst,cdempqrst
A=ecd A! B%prst B%ps B! A=bce A=abce A=cabe A! A=bcde B%sqtp A! B!|ecd,ecdps,cpsabe,psbcde,sqbcdetp
A=bde A! B=pqrst A=abc B! B=rqp A=acdeb A! B! A=abcde A!|bde,bdepqrst,acdepqrstb,acderbqp,arbqpcde
A%ebcda A! m@3 A%abe A%cde A%abcd n@8 B%prs n@- A! B!|ebcda,ebcmda,ebcmdan,ebcmda,abcmd,abcmdprs
A%abd A! A%abc A! A%dbeca m@2 B=spqt n@8 A! m@3 B!|abd,abc,abmc,abmcn,dbmenca,dbemnca,dbemncaspqt
A=c A! B%qst A=db m@2 B! A!|c,cm,cmqst,mqstdb
A=ad A! n@6 A=c m@- B%qrst B! A!|ad,adn,adn,adnqrst,nqrstc
A%bcde A! n@1 B%qrs A%bcde A! A%bcde B! A! m@4 A%deba A!|bcde,bncde,bncde,bncdeqrs,bncdeqrs,bncdmeqrs,dnebmaqrs
A%edca A! B%pqrt A%cea n@1 n@3 A%bcd A! A%ce A%ca B! A! B%qr B!|edca,endca,edcna,bcdn,bcdnpqrt,canpqrt,canqr
A%bd A! A%ce n@- m@8 m@7 A!|bd,bd,bdm,bdm,cem
A=ade A! n@0 A=dcab m@5 m@1 A=cbda A! B?ps B!|ade,nade,nadem,nmade,nmcbda,nmcbda
A=ce A! A=cabd A=c A!|ce,c
A%de A! A%bce e@0 A! n@8 m@- A%dcb A!|de,ed,cbe,cben,cben,cdbn
A%eab A! B=pqrst n@- A%dabce m@- m@6 n@3 A! B!|eab,eab,eab,eabm,eabnm,dabnmce,dabnmcepqrst
A=abd A! B?rs n@2 m@4 A=d m@1 n@- B! A! A=abe B=pqr B! A!|abd,abnd,abndm,ambnd,ambd,ambd,md,mdpqr,mpqrabe
A=abce A! A=abce B=qtrsp n@- A=bead n@4 A! m@5 B!|abce,abce,abcen,benad,benadm,benadmqtrsp
A=cde A! A=d A! A=ace A! m@7|cde,d,ace,acem
A%ebc A! B=- A%abcde m@2 A! m@5 m@2 m@- B! A%abcd B=rs B! A!|ebc,ebmc,abmcde,abcdem,abmcde,abcde,abcde,abcders,abcdrs
A=acdb A! B=st B! A=abc A!|acdb,acdbst,abstc
A=bd A! B=sqpt A=abd B! m@7 B=prst A! B!|bd,bdsqpt,bdsqptm,abdsqptm,abdprstm
A=bdae A! A=acde B=_/pr B! A! B=qt/r A=a A=cbdae B! A!|bdae,bdaepr,acdepr,acderqt,cbdaerqt
A=cdbe A! B=qt/sp B! B=rs/_ A=bcde B! A!|cdbe,cdbeqtsp,cdbers,bcders
A%bc A! n@0 B=prt m@6 n@0 B=rpst B! A%abd B~ m@3 A!|bc,nbc,nbcm,nbcm,nbcmrpst,nbcm,nbcm,nabmd
A=c A! B=_/srtq B! n@2 B?ps r@8 n@- A=bdac n@2 B! A!|c,csrtq,csnrtq,csntqr,cstqr,csntqr,cn,bdacn
A=bcea A! m@1 n@0 m@4 B=pqst A=cba B! A!|bcea,bmcea,nbmcea,nbcema,nbcemapqst,ncmbapqst
A%dabec A! n@0 A%cadbe B?qrst m@3 B! A!|dabec,ndabec,ndambec,ndambec,ncamdbe
A=cdeb A! B%qrst B! B%ptrq A=abced B! B%qtr A=_ A! B!|cdeb,cdebqrst,cdebptrq,ptrq,qtr
A%dceab A! A%daebc b@0 A! n@1 B%ps B%qrt B! B%qrst m@5 B!|dceab,bdcea,cdaeb,cndaeb,cndaebqrt,cndaembqrt,cndaembqrst
A=ab A! B=qr/_ B! A=ecbad A! n@8 B~|ab,abqr,ecbqrad,ecbqradn,ecbadn
A=bcd A! n@3 m@- m@0|bcd,bcdn,bcdn,mbcdn
A=abe A! m@1 n@0 m@6 A=cbade A! m@2|abe,ambe,nambe,nabem,ncbadem,ncmbade
A=caeb A! B=t/r B! n@- B=prs/t B!|caeb,caebtr,caebtr,caebprst
A=ace A! A=abcde A! n@6 m@-|ace,abcde,abcden,abcden
A%acde A! A%abce n@- B=pqrst n@7 A%ade n@2 B! A!|acde,acde,acden,acnde,acndepqrst,adnepqrst
A=cbaed A! n@2 n@2 B=_/prs B!|cbaed,cbnaed,cbnaed,cbnaedprs
A=acde A! B%tqsp A=acd n@- B! B%strq A! B~|acde,acde,acdetqsp,acdtqsp,acd
A=deca A! B%tsq n@- m@3 A=acbed B?spq m@0 n@2 A! m@8 B!|deca,deca,decma,mdeca,mdneca,mnacbed,nacbedm,nacbedm
A=be A! A=bedac m@6 B=pqst A! m@7 m@- B!|be,bem,bemdac,bedacm,bedac,bedacpqst
A=deca A! B=qrst B! A=cde B=- B! A!|deca,decaqrst,deca,cde
A=ae A! n@- B=qrs n@- A=bc m@5 B! A!|ae,ae,ae,aem,aemqrs,mqrsbc
A=abde A! m@2 A=bea m@4 m@- n@- A!|abde,abmde,abdem,abde,abde,bea
A=abd A! B%pqrt m@1 B%prst B%stqp B!|abd,ambd,ambdstqp
A%abcde A! m@8 n@2 B=rst n@- B! m@-|abcde,abcdem,abncdem,abcdem,abcdemrst,abcderst
A=abdc A! B=rqpt n@- B=qs A=abe m@1 A=cb n@1 B! A!|abdc,abdc,ambdc,anmbdc,anmbdcqs,nmcqsb
A=abde A! A=ab n@6 A!|abde,abden,abn
A%abcd A! A%bec B=rt n@3 B! n@7 m@0 A!|abcd,abcnd,abcndrt,abcdrtn,mabcdrtn,mbecrtn
A=e A! A=aebcd n@- A=abce m@0 A=bd A=aebc A! A=edc B%pqrst B! A!|e,e,me,maebc,maebcpqrst,medcpqrst
A=ae A! n@- B%pqrst B! B%pt q@4 B%q n@- B!|ae,ae,aepqrst,aeprqst,aeprqst,aeq
A=be A! m@2 B=pqrs A=abcd A! B!|be,bem,abmcd,abmcdpqrs
A=cde A! n@6 A=bcd A! A=abe B=pqst A! B!|cde,cden,bcdn,abne,abnepqst
A=daec A! A=abcde B=_/s A=bae m@1 m@0 A! B!|daec,dmaec,mdaec,mbae,mbaes
A=abde A! B=pr B! A=bdcae B=rqs p@6 m@7 n@5 B! A!|abde,abdepr,abderp,abderpm,abdernpm,abdernmqs,bdcaernmqs
A=abce A! B=s/rq B=pqr/_ B! A=abe A!|abce,abcepqr,abepqr
A=abce A! A=cde n@- B%pr n@5 B! A!|abce,abce,abcen,abcenpr,cdenpr
A=ae A! n@2 n@3 A=dea n@5 A!|ae,aen,aen,aen,dena
A=acd A! B=qtsp A=ecb A=ced B=pqrt B=qrs B! A!|acd,acdqrs,cedqrs
A=dce A! B%rs A=cead B?qrs n@4 e@5 A! B!|dce,dcen,dcne,cnead,cnead
A=dac A! B=pqrst A=abcde A=cde B! B=stqp n@3 A! B!|dac,dacpqrst,dacnpqrst,cnpqrstde,cnstdeqp
A=be A! A=cedba A! B?qts A=be B! A=_ A!|be,cedba,cedba,_
A=abd A! n@8 B=- n@- n@5 m@7 B! m@2 n@- B=psq B!|abd,abdn,abd,abdn,abdnm,abdnm,abmdn,abmd,abmdpsq
A=bcde A! n@0 B=rq n@- A=cdeb A! B!|bcde,nbcde,bcde,cdeb,cdebrq
A=ace A! A=ba A! A=ceda A=abde n@2 A!|ace,ba,ban,anbde
A=ae A! B=rt A=eac B! A! m@6 B=rs m@6 B=rt B!|ae,aert,ertac,ertacm,ertacm,ertacm
A=ebacd A! B=t/qpr A=badce A=bcead A! B!|ebacd,bcead,bceadtqpr
A=aed A! A=cdeb m@4 A! m@6 A=abce A!|aed,aedm,cdmeb,cdebm,abmce
A=abcde A! B?prs n@0 A=cba A=bcde B! m@- A! A=abce B%pqst A! B!|abcde,nabcde,nabcde,nabcde,nbcde,nabce,nabcepqst
A%dec A! B%prts B! n@7 m@4 B%qrst B%qps B!|dec,decprts,decprtsn,decpmrtsn,decqmpsn
A=dca A! n@- B=s/prt B! n@5 A=cbaed n@6 n@8 A!|dca,dca,dcasprt,dcaspnrt,dcasprnt,dcasprtn,cbasprtned
A=acde A! n@7 A=decab m@4 B%srtpq B%rsqt A=cde A! B!|acde,acden,acdemn,cdemn,cdemnrsqt
A=abce A! A=bde n@0 A!|abce,nabce,nbde
A=abde A! B=- A=abce A! B!|abde,abce,abce
A=cae A! n@8 A=abcde B%sp B%rstqp B! A=bce B%p B! A!|cae,caen,caenrstqp,caenp,bcenp
A=bea A! A=bad n@7 B=psq A! m@1 B!|bea,bean,band,bmand,bmandpsq
A%ace A! A%bec m@- B=_ B! A%ca B=srp B! A!|ace,ace,ace,acesrp,casrp
A=adcbe A! n@- n@8 A=abcde B=prstq A! B!|adcbe,adcbe,adcben,abcden,abcdenprstq
A=bcde A! A=edb A! B=qrs/t n@1 B! m@4|bcde,edb,endb,endbqrst,endbmqrst
A%bcde A! n@3 A%bced B=pq n@0 A! B!|bcde,bcdne,nbcde,nbced,nbcedpq
A=aec A! B=ps/_ B=q/rst n@- n@- B!|aec,aec,aec,aecqrst
A=bcde A! A=abce B%pqrs A! B!|bcde,abce,abcepqrs
A=bcd A! A=bde m@5 B=t/pr A! n@3 B! B=p/qst B!|bcd,bcdm,bdme,bdmne,bdmnetpr,bdmnepqst
A=cbaed A! A=bace m@2 B=q/t B=_/pqs m@5 A! B=qt/_ B! A=dc A!|cbaed,cbmaed,cbaedm,bacem,bacemqt,dcmqt
A=edb A! A=acde n@5 B=- B=qrs B=rst e> B! A!|edb,edbn,dbn,dbnrst,acdnrste
A%cabe A! m@2 A%ecabd A! B=- A%de m@3 A! n@6 B!|cabe,cambe,ecmabd,ecambd,dem,demn,demn
A=ae A! A=a A=abcd A! m@- B%pst B!|ae,abcd,abcd,abcdpst
A=decb A! n@8 m@1 m@- B%qrs B! m@4 B?prs B!|decb,decbn,dmecbn,decbn,decbnqrs,decbmnqrs,decbmn
A%dca A! n@7 n@6 A%cead B%rpsq B%rpts m@5 n@7 A%cebda B! A!|dca,dcan,dcan,dcanm,dcamn,dcamnrpts,cebmnrptsda
A%ac A! A%abe A! n@7 m@6 m@6 A%de A!|ac,abe,aben,abenm,abenm,denm
A=de A! B=- A=bea A! B=pqst m@- B=qst n@- m@8 B!|de,bea,bea,bea,beam,beamqst
A%abcde A! A%abcde m@4 m@- A! m@2 n@4|abcde,abcdme,abcde,abcde,abmcde,abmcnde
A%de A! A%c B=pqrst A%abcd m@4 A%ade n@4 A! B!|de,dem,demn,admne,admnepqrst
A=bea A! B=_/p m@0 m@6 B!|bea,mbea,beam,beamp
A=cead A! n@4 B=qrt/_ m@1 m@6 B! B~ A=cde n@- A!|cead,ceadn,cmeadn,ceadnm,ceadnmqrt,ceadnm,ceadm,cdme
A=dac A! m@2 A=abd A! B=p/qr B!|dac,damc,ambd,ambdpqr
A=ab A! A=ebd B=rs A! m@7 A=adc B! B=ps m@- B! A!|ab,ebd,ebdm,ebdmrs,ebdrs,ebdps,adpsc
A=bceda A! n@- B=p/qt A=abcde m@0 m@4 A=bce A=ae n@- A=acd B! A!|bceda,bceda,mbceda,bcedma,bcedma,bcedmapqt,mapqtcd
A%ad A! A%daebc A%bad A! A%a A! B%trqsp B%ptrs B!|ad,bad,a,aptrs
A=ade A! B=pqrs B! n@7 B=qts A=cbd B! A!|ade,adepqrs,adepqrsn,adeqtsn,cbdqtsn
A=ecdb A! B=rt B! n@5 A=cebd A!|ecdb,ecdbrt,ecdbrnt,cebrntd
A%bda A! n@2 B=srq A%ad A! A%abec A! A%bc A! B!|bda,bdna,adn,abnec,bcn,bcnsrq
A=dae A! A=dbea n@1 A! B=pst B!|dae,dnae,dnbea,dnbeapst
A=abce A! A=acde n@3 n@2 A! A=ecad m@3 e> A!|abce,abcne,abnce,ancde,ancmde,ancmd,nmcad
A%bc A! n@7 A%abde n@1 A!|bc,bcn,bnc,anbde
A%eacdb A! A%aeb B%qtsp B! n@4 A!|eacdb,eacdbqtsp,eacdnbqtsp,aebnqtsp
A=beca A! n@6 B?rtpqs A=bde A! B!|beca,becan,bden,bden
A%bce A! B=pqt A%a B! A%cdbea b@4 b> n@2 B=tqs A%abcde n@7 B! A!|bce,bcepqt,cepqbt,cepqt,cenpqt,cepqtn,cetnqs,bctnqsde
A=ecabd A! m@0 m@8 m@5|ecabd,mecabd,ecabdm,ecabdm
A=ecdb A! m@0 n@- m@4 A=cedba A! n@2 n@7|ecdb,mecdb,mecdb,ecdbm,cedbma,cendbma,cedbman
A=ceda A! B=pqrs m@5 A=acde B=- B=qrst A! n@6 B!|ceda,cedam,amcde,amcden,amcdenqrst
A=ce A! B%qrspt A=ace A=ecad m@3 B! A!|ce,cem,cemqrspt,emqrsptcad
A=ed A! A=ace A! m@2 B=- A=de A! B!|ed,ace,acme,mde,mde
A=acde A! A=ebc n@4 B=r/stp n@0 e> A! B=p/qst B!|acde,acden,nacde,nacd,nbc,nbcpqst
A%abcde A! m@7 A%be A! B=sqt n@- m@- B!|abcde,abcdem,bem,bem,be,besqt
A%cba A! B=qs A%bde m@4 B=rpts n@- B=t B! A!|cba,cbam,cbam,cbamt,bdemt
A=be A! A=bce B?rqstp B! B=_/prs A=de A=dbac B! A!|be,be,beprs,dbprsac
A=bcda A! A=cad A=ad B?sqr B%qrt A! A=cde B! A!|bcda,ad,adqrt,cdqrte
A=debc A! B=qts A=bcd B=rs B=qrst m@7 m@6 B! A!|debc,debcm,debcm,debcmqrst,bcmqrstd
A=ed A! A=bc n@- A! n@7 A=abe A!|ed,ed,bc,bcn,abne
A=cde A! A=_ e@0 e@2 B=pqrst B! A!|cde,ecd,cde,cdepqrst,pqrst
A=aed A! A=baced n@- A! A=edcb B?qrst m@- A=abde m@0 A! B!|aed,aed,baced,baced,mbaced,mabde,mabde
A%abcde A! m@5 m@4 A%eba c> A%abcd A!|abcde,abcdem,abcdme,abdme,abdm
A=abde A! A=abe n@7 A! A=bc A! A=ade B=pt A! B!|abde,abden,aben,bnc,nade,nadept
A=ba A! B=pts/_ B! m@7 B=tr/q n@8 B!|ba,bapts,baptsm,baptsmn,batmnrq
A=abd A! A=abcde A! B=tqsrp m@7 B! m@2 B=- B=pqst B! B=tsp B!|abd,abcde,abcdem,abcdemtqsrp,abmcdetqsrp,abmcdepqst,abmcdetsp
A%ec A! A%dec B%tq A%bec A! B! B%qrst A%dc B! A!|ec,bec,bectq,becqrst,dcqrst
A%ed A! n@7 n@0 m@2|ed,edn,ned,nemd
A=abce A! A=ec m@6 m@4 B=srpqt b@8 m@1 A! B!|abce,abcem,abcem,acemb,amceb,mec,mecsrpqt
A%dbae A! A%cbed a> m@- d> A! n@- B%rqts A%cde A! B!|dbae,dbe,dbe,be,bd,bd,d,drqts
A=cadb A! B=tqpsr B=qrs B=pr m@5 B! B=ptqsr A=abd B! m@5 A!|cadb,cadbm,cadbmpr,cadbmptqsr,cadbpmtqsr,abpmtqsrd
A%ebda A! A%be n@0 A! B=p/qrst A%cbaed n@7 A! B!|ebda,nebda,nbe,ben,cbnaed,cbnaedpqrst
A=dcb A! A=bdc B=pq/s B=tr/_ A! B!|dcb,bdc,bdctr
A=cde A! A=cab B%qrs A! m@3 m@2 A=cbe m@5 A! B! n@2|cde,cab,cabm,camb,cabm,cbme,cbmeqrs,cbnmeqrs
A=ac A! m@8 A=dcaeb A=abce n@- n@1 B%tqrps A! m@- B! m@-|ac,acm,acm,ancm,anbcme,anbce,anbcetqrps,anbcetqrps
A=aebc A! A=_ m@- A! A=cea n@0 A=abce A!|aebc,aebc,_,n,nabce
A%acde A! A%eadc B=spt B=rt A! m@7 m@- A%ec A! B!|acde,eadc,eadcm,eadc,ec,ecrt
A=acd A! A=_ m@- A=bcda n@2 B=qst B! A!|acd,acd,acnd,acndqst,bcndqsta
A=ceba A! n@1 B?pts A=bda n@4 B! A!|ceba,cneba,ceban,ceban,bdan
A=abe A! A=abe A! B=sprt/_ A=ac B! B~ n@7 A!|abe,abe,abesprt,abe,aben,anc
A=acde A! B%qrts B! B%sptq B!|acde,acdeqrts,acdesptq
A=abcde A! n@5 A=d A=_ B=qs m@2 m@- n@- A! B!|abcde,abcden,abmcden,abcden,abcde,_,qs
A=ebca A! m@1 A=c A=abd A!|ebca,embca,mabd
A=cbd A! A=cdae B=_/_ A! n@5 B!|cbd,cdae,cdaen,cdaen
A=ab A! m@5 A=abcde A! m@4 B=qst B! A=bcde A!|ab,abm,abmcde,abcdme,abcdmeqst,bcdmeqst
A=acdb A! A=d B=r B! A! B=stp m@- B~|acdb,acdbr,dr,dr,d
A=cdea A! B=pqrs/_ A=ab m@8 B! B=rt/pqs A=abce A! A=dbac n@1 n@8 A=bad B! A!|cdea,cdeam,cdeampqrs,ampqrsbce,anmpqrsbce,ampqrsbcne,amrbcnetpqs,mrbntpqsad
A=deca A! B=s/pr A=a B=qr/t e> A=acde n@8 B=pq/rst A! B!|deca,dca,dcan,ancde,ancdepqrst
A=d A! B%qrst B! n@0 B?pst A=e m@6 B%qrps A=e A! B!|d,dqrst,ndqrst,ndqrstm,nqrstme,nqrpsme
A=cb A! A=ce A!|cb,ce
A=dcabe A! B%qrst A=d d> A! B!|dcabe,cabe,_,qrst
A=abc A! n@- B=qrtp n@2 B! A=cb m@- m@7 n@- A=abde A!|abc,abc,abnc,abncqrtp,abncqrtp,abncqrtmp,abcqrtmp,abqrtmpde
A=becad A! A=ae B=psr n@7 A! B!|becad,becadn,ane,anepsr
A=abcde A! A=abce B%tsrq B! A=abde n@2 n@0 A! A=cb A!|abcde,abcdetsrq,abncdetsrq,nabcdetsrq,nabdetsrq,ncbtsrq
A=cbeda A! B=sqprt B! B=trqsp B~|cbeda,cbedasqprt,cbeda
A=eb A! B=trq A=bce A! A=deca m@6 m@6 B! A!|eb,bce,bcem,bcem,bcemtrq,demtrqca
A=cd A! A=bce m@6 A! n@4 n@- B%ptsq B!|cd,cdm,bcme,bcmen,bcme,bcmeptsq
A%aced A! B?qrst A%a n@3 d> n@7 A%abce B! A!|aced,acend,acen,acen,acen,abcn
A%bd A! A%edac m@7 B=prt/_ B! A! m@3 A%deacb A!|bd,bdm,bdmprt,edmprtac,edpmrtac,depmrtacb
A=abde A! A=c B=prts A! A=bcd B=- A=dea B! B?pqrst A! B!|abde,c,c,dea,dea
A%bd A! A%abc B=rs/t B=tprq/_ m@5 A! n@3 B!|bd,bdm,abmc,abmnc,abmnctprq
A%bde A! B=pqrst B=prst A%bcde B! B=qs m@- B! A!|bde,bdeprst,bdeprst,bdeqs,bcdqse
A%abde A! B=pqrst B! B=qrs m@1 B! A%de B=qrt B! A!|abde,abdepqrst,ambdepqrst,ambdeqrs,ambdeqrt,dmeqrt
A=becad A! m@1 m@- m@- A=ebdc m@8 A!|becad,bmecad,becad,becad,becadm,ebdmc
A=eba A! B=rtsp m@1 A=bdae B! A!|eba,emba,embartsp,mbdartspe
A%acde A! B=- n@- B! m@5 B~|acde,acde,acde,acdem,acdem
A=bd A! m@6 B=prs B! B=pqst A=ace A! B!|bd,bdm,bdmprs,mprsace,mpqsacet
A=ebcd A! n@6 A=abc m@- c> A=bcde n@3 A!|ebcd,ebcdn,ebcdn,ebdn,ebdn,bdne
A=cde A! A=cadeb A! A=deb A!|cde,cadeb,deb
A=bdea A! m@8 A=acb A=cbe m@- A! A=aedbc e> A=ace A!|bdea,bdeam,bdea,cbe,cb,ac
A=abde A! A=abde A=dcbe B=qs A! A=abde B! A!|abde,dcbe,dcbeqs,abdeqs
A=bac A! m@8 B=pqrt n@2 A=ac B=tqrs A! B! A=aebdc A!|bac,bacm,bancm,ancm,ancmtqrs,anebdcmtqrs
A%bce A! B%pt B! B%spqr p@6 n@5 m@- B!|bce,bcept,bcetp,bcetpn,bcetpn,bcepsnqr
A=acd A! B=pqrt B! m@- n@7 B=pqrt A=eacb n@4 B! a@4 A=ab A!|acd,acdpqrt,acdpqrt,acdpqrtn,acdpnqrt,acdpnqrt,cdpnaqrt,pnaqrtb
A=ab A! B=pr/s n@6 B=prs/t A=cde B=rs/_ n@- B! A!|ab,abn,ab,abrs,rscde
A%ca A! m@1 A%acde A! B=_/s n@2 A%abc m@7 A! B!|ca,cma,amcde,amncde,ancdem,anbcm,anbcms
A%bac A! A%abce A! n@- n@3 A%bde B=qr B! A!|bac,abce,abce,abcne,abcneqr,bdenqr
A=acde A! m@0 A=bcad B=prst A! A=b A! B!|acde,macde,mbcad,mb,mbprst
A=ead A! n@8 B=pqst A=d A! B!|ead,eadn,dn,dnpqst
A=bce A! B?trpq A=abde m@4 A! B!|bce,bcem,abdem,abdem
A=edba A! A=abcde n@- n@5 n@- n@7 n@- B=rt A=bcde B! b@8 A!|edba,edba,edban,edba,edban,edba,edbart,edartb,rtbcde
A=aebcd A! A=eda B%sqtpr A! n@3 A=badec B%qtsr B%trpq B! A!|aebcd,eda,edan,edantrpq,bantrpqdec
A=bcde A! B=- A=eabd B! A! m@- B=qrst m@0 B=rs B!|bcde,bcde,eabd,eabd,meabd,meabdrs
A=_ A! A=abd A=de A=cba B=q/r n@5 A! B=pqr/st B?pqrst B!|_,n,ncba,ncba
A=dca A! A=bde A! m@5|dca,bde,bdem
A=de A! n@- m@5 A=adb n@- A!|de,de,dem,dem,admb
A=de A! m@4 n@- m@3 A=ae A!|de,dem,dem,dem,aem
A%de A! n@1 A%abcde A! A%ab A%abde n@8 B=s A! B!|de,dne,anbcde,abcden,abden,abdens
A=abcde A! B=qrs/_ A=bae B! A!|abcde,abcdeqrs,baeqrs
A%eab A! n@3 B=ps B=r B!|eab,eabn,eabnr
A=ecba A! n@0 A=bdeac m@4 n@4 m@4 m@6 A! B%tr B!|ecba,necba,necbma,ecbmna,ecbnma,ecbnam,bndeamc,bndeamctr
A%abe A! n@1 n@3 A%ace B=pqs/t B=pr/_ m@2 B=qts/_ n@- B! n@- A!|abe,anbe,aben,abmen,abme,abmeqts,abmeqts,acmeqts
A=eacb A! m@8 m@- B=- B! A=bcd m@1 A! n@8 m@7|eacb,eacbm,eacb,eacb,emacb,mbcd,mbcdn,bcdnm
A=ade A! n@- B%qsp B! B~ A=abcd A! n@-|ade,ade,adeqsp,ade,abcd,abcd
A=ade A! A=d B=tsprq B! m@2 B=pqst B! A!|ade,adetsprq,admetsprq,admepqst,dmpqst
A%abce A! n@0 m@- A%cd A! m@1 B%rs B?pqr B!|abce,nabce,nabce,ncd,nmcd,nmcd
A%eadbc A! A%ade B=prst B! n@- B=prs a@8 r@8 A! B!|eadbc,eadbcprst,eadbcprst,edbcprsta,edbcpstar,aepstdr,aepsdr
A%abde A! m@5 n@0 B=rpt B=pqrst B!|abde,abdem,nabdem,nabdempqrst
A%bcde A! B=sq A%dea B! n@- B=pqrs n@- B! A!|bcde,bcdesq,bcdesq,bcdesq,bcdepqrs,deapqrs
A=eac A! A=ace n@3 A=d n@2 n@8 A!|eac,eacn,eanc,eacn,nd
A=abc A! B=pqrt B! m@- B=pqrst n@6 B~ A=be A=ae A=acd A!|abc,abcpqrt,abcpqrt,abcpqrnt,abcn,acnd
A=ebd A! n@6 B=ptrq n@- A=ac B! A!|ebd,ebdn,ebd,ebdptrq,ptrqac
A%abde A! B=sqtp A%acd n@1 m@- B! m@6 A!|abde,anbde,anbde,anbdesqtp,anbdesmqtp,ancdsmqtp
A=dbea A! B=qtsrp A=abde n@1 B=t B! A!|dbea,dnbea,dnbeat,natbde
A=bde A! n@- m@7 m@2 n@4 A=bcd n@0 A!|bde,bde,bdem,bdme,bdmen,nbdme,nbcdm
A=d A! m@0 B=rpt A=abe B! A!|d,md,mdrpt,mrptabe
A=abcde A! n@5 m@8 m@2 A=ad m@- B%pqrt A! B!|abcde,abcden,abcdenm,abmcden,abcden,adn,adnpqrt
A=bcd A! B%tr B! n@0 A=ec B%prst B! A!|bcd,bcdtr,nbcdtr,nbcdprst,necprst
A=ab A! n@7 B=p/rs B! A=d A!|ab,abn,abnprs,nprsd
A%aeb A! B%rt n@8 B! B%pqrt A%d A%eca A! m@- B! A%adec m@2 A!|aeb,aebn,aebnrt,ecanrt,ecanrt,ecanpqrt,ecmanpqrt,admenpqrtc
A=dcbe A! n@0 A=ce B=srtp m@6 B=pqst B! A=de A!|dcbe,ndcbe,ndcbem,ndcbempqst,ndempqst
A=bcd A! n@1 n@6 A=cd n@4 n@2 m@1 A!|bcd,bncd,bcdn,bcdn,bcnd,bmcnd,mcnd
A=_ A! A=abcd B=p/tr B! B=q/tsp B! B?trps B=pqst/_ B! A!|_,ptr,tqsp,pqst,pqstabcd
A=dbe A! n@1 A=dcbe n@4 m@7 B%prqs B! B%rt B! A!|dbe,dnbe,dben,dbenm,dbenmprqs,dbenmrt,dcbenmrt
A=abcde A! B=- A=e A! B!|abcde,e,e
A=aced A! A=eadc m@1 A=ae m@1 A=abcd A!|aced,amced,amced,ambcd
A%bd A! m@6 B%rst m@7 m@- m@5 A%bce B! A!|bd,bdm,bdm,bd,bdm,bdmrst,bcmrste
A%daeb A! B=trpq n@5 A%dcea B! B=tp A! B!|daeb,daebn,daebntrpq,dceantrpq,dceantp
A=eadb A! n@4 m@5 A=b B=pqr/t m@- n@2 B! A!|eadb,eadbn,eadbnm,eadbn,eandb,eandbpqrt,nbpqrt
A=e A! B=srqt B=rqp B! B=tqrp B! n@- m@-|e,erqp,etqrp,etqrp,etqrp
A=bad A! B=qrt A=ceabd A=abcde n@7 A=d B! A!|bad,badn,badnqrt,dnqrt
A=beac A! A=ade A! n@2 B=pqrst B! n@2 A=ebda B=qrst A=bacd B=sprqt A! B!|beac,ade,adne,adnepqrst,adnepqrst,bacdnpqrst,bacdnsprqt
A=abcde A! A=abd a@1 A! n@1 A=abce A!|abcde,bacde,bad,bnad,bnace
A=abc A! A=abcd A! A=abd m@3 m@8 B=_/prst B! A!|abc,abcd,abcmd,abcdm,abcdmprst,abdmprst
A%acd A! B=q/psrt B=_/r A%badc A! A%abcde B! B=t/qps n@6 A! m@- B!|acd,badc,badcr,badcrn,abcdrne,abcdrne,abcdnetqps
A=abce A! A=abcd A! B=rst/_ B!|abce,abcd,abcdrst
A=acde A! A=b A=bce d@8 B=prst A=acde A! B!|acde,aced,aced,acedprst
A%bcde A! B=r/tps n@8 m@2 A%edb n@2 A! B!|bcde,bcden,bcmden,bcnmde,ednmb,ednmbrtps
A=dab A! A=abcde A!|dab,abcde
A=abde A! m@7 B=r/tq n@- m@- B!|abde,abdem,abdem,abde,abdertq
A=bcde A! A=adeb B=prt n@3 B! B=sqrt A! m@3 n@7 B!|bcde,bcdne,bcdneprt,adneprtb,adnmeprtb,admeprtnb,admesqrtnb
A=bcde A! A=ace A! A=abce B=qst m@0 A! B!|bcde,ace,mace,mabce,mabceqst
A=e A! B=rt n@7 A=acd n@8 A! B! B~ A=ade A!|e,en,en,nacd,nacdrt,nacd,nade
A=cebd A! B%pqrst B! B%rst n@- p> B!|cebd,cebdpqrst,cebdpqrst,cebdqrst,cebdst
A=ba A! B=qrs m@- n@1 n@5 B=qpr B=pqrs B=rtp m@- B!|ba,ba,bna,ban,ban,banrtp
A=bde A! A=ecbad A! n@- n@6 B=pqst/_ A=abcd B! A!|bde,ecbad,ecbad,ecbadn,ecbadnpqst,abcdnpqst
A=bed A! n@1 B%rs m@- B! B~ n@0 A=abce A!|bed,bned,bned,bnedrs,bned,nbed,nabce
A=cde A! A=eadc B=spqtr m@6 A=abcde A! B! B=sqrp A=bde B! A!|cde,cdem,abcdem,abcdemspqtr,abcdemsqrp,bdemsqrp
A=ceadb A! m@3 B=pq/s B=p/s A=cdbae A! A=abcde B! A!|ceadb,ceamdb,cmdbae,cmdbaeps,mabcdeps
A%dace A! A%dbc B?ps A! m@6 A%acde A%d n@4 d> B! A!|dace,dbc,dbcm,dbcmn,bcmn,bcmn,mn
A=dab A! B=prst n@5 A=acd n@- B! A!|dab,dabn,dab,dabprst,aprstcd
A=ade A! B?r m@- B!|ade,ade,ade
A=ce A! A=ade B=qrt m@5 A! B! A=abde m@- B=qrpst B! A!|ce,cem,adem,ademqrt,adeqrt,adeqrpst,abdeqrpst
A=abcde A! B%tspr B%pqrs A=acbed A! m@7 B! B%prs B!|abcde,acbed,acbedm,acbedmpqrs,acbedmprs
A=abcde A! n@0 A=cdae n@3 A! A=c B%pqrst A! B!|abcde,nabcde,abcnde,cndae,cn,cnpqrst
A=adec A! m@7 B%qr m@4 B%pqrst A=a A! B!|adec,adecm,adecm,am,ampqrst
A=ec A! m@8 n@3 B?qst B=_/st A=bcea A! B=_/srq n@3 A=ade A! B!|ec,ecm,ecmn,bcmnea,bcmnea,mnade,mnadesrq
A%ade A! A%bcde A%caedb A%eba A! m@- m@8 A%abd A!|ade,eba,eba,ebam,abdm
A=cde A! B=- m@0 n@6 B! A=abc A!|cde,mcde,mcden,mcden,mabcn
A%dec A! A%cd m@- m@- n@- B=q/rs m@- B=p/_ n@- B! A!|dec,dec,dec,dec,dec,dec,decp,cdp
A=bacd A! B%pq m@- A=eac A! n@8 B%pst m@3 m@0 m@1 B!|bacd,bacd,eac,eacn,eacmn,meacn,emacn,emacnpst
A=abc A! B%pqrst B! B%pt A=acde B! b@0 B?sq A! B!|abc,abcpqrst,abcpt,bacpt,acptde,acde
A%bdae A! n@2 A%bcde A%ecabd B=_/t B! A!|bdae,bdnae,bdnaet,ecnabtd
A=edab A! m@3 B=rp/_ A=ba B=pqt/_ B=_/qrst A! A=bcde A! B!|edab,edamb,mba,mbcde,mbcdeqrst
A%beadc A! A%db B=pqs n@7 n@5 A! A%cae B! n@- A%ce B=ts A! B!|beadc,beadcn,beadcn,dbn,dbnpqs,dbpqs,cepqs,cets
A%beac A! A%abcd A! A%ab B%qsr B%ps B! A!|beac,abcd,abcdps,abps
A=abcde A! n@3 B=- n@3 B!|abcde,abcnde,abcnde,abcnde
A=acde A! m@6 A=abde B=pqst A! A=aecb B! A!|acde,acdem,abdem,abdempqst,aempqstcb
A=abcd A! B=sqt/p n@4 n@5 A=bd B! B=q/rs B! d> c@3 B=p/qrst A! B!|abcd,abcdn,abcdn,abcdnsqtp,abcdnqrs,abcnqrs,abncqrs,bnqrs,bnqrspt
A%acde A! m@0 B%pqrt A%daebc m@8 a@4 A! B!|acde,macde,acdem,cdema,aebmdc,aebmdcpqrt
A=dce A! A=cab B%qts A=abcd n@1 B! m@- B~ A!|dce,dnce,dnceqts,dnceqts,dnce,nabcd
A=cd A! A=b A=acd n@- B=- A=bce B! A!|cd,cd,cd,bce
A%bcd A! m@0 B=pqs B!|bcd,mbcd,mbcdpqs
A=ace A! A=ae m@- m@- B%qpts A! B!|ace,ace,ace,ae,aeqpts
A=ca A! m@1 A=abcde m@3 m@4 A! n@8|ca,cma,cam,cam,ambcde,ambcden
A=abce A! m@0 n@2 A=acde B=- A=abcd n@8 n@3 A! B!|abce,mabce,manbce,mabcen,mabnce,mabncd,mabncd
A=abec A! n@8 n@3 B=p/r A=eacdb A! B=t/psr A=ecba B! m@- A!|abec,abecn,abenc,enacdb,enacdbtpsr,enacdbtpsr,encbtpsra
A%ecb A! B=qprs A%aebc A! A%abcde A! B!|ecb,aebc,abcde,abcdeqprs
A=abcde A! n@7 m@1 n@- B%qr B!|abcde,abcden,ambcden,ambcde,ambcdeqr
A=acd A! B%pq B! m@1 n@2 B%psrq q> A=ade B! A!|acd,acdpq,amcdpq,amncdpq,amncdp,amncdprq,amndprqe
A=ae A! A=badc B%pqrst m@4 B! B%qpsrt n@3 m@5 B! e@4 A!|ae,aem,aempqrst,aemnpqrst,aenpqmrst,aenqpmsrt,anqpemsrt,banqpmsrtdc
A%bdc A! m@2 A%acde c> A!|bdc,bdmc,bdm,acme
A=b A! B=qst B! n@- A=ade A! m@6 B=rst m@5 B!|b,bqst,bqst,qstade,qstadem,qstadme,rstadme
A=bcde A! A=ca n@- B=tp B! m@4 A!|bcde,bcde,bcdetp,bcdemtp,cmtpa
A=dacb A! A=ecba a@2 A=ace A! n@0 B=qst m@4 B!|dacb,dcab,cae,ncae,ncaem,ncaemqst
A%ace A! B=qrst A%be A! B! B=rqs n@3 A%abce A! B!|ace,be,beqrst,beqnrst,abqnrstce,abnrqsce
A%dbce A! n@8 m@6 B%p A%abc B! B%stpr n@- B! A! n@-|dbce,dbcen,dbcenm,dbcenmp,dbcemp,dbcemstpr,abcmstpr,abcmstpr
A=aebc A! A=dbca A! A=cbda B?sqtp n@8 B! n@8 m@6 B=q/_ B! b> A!|aebc,dbca,dbcan,dbcan,dbcan,dbcanm,dbcanmq,dcanmq,cbdanmq
A=bc A! B=sqt m@- A=adcb B! B~ A=abcde A!|bc,bc,bcsqt,bc,abcde
A=ab A! B=p/qt B! B=_/stprq B!|ab,abpqt,abstprq
A%abde A! B=pqrs n@1 A%ac n@2 A! B!|abde,anbde,abnde,acn,acnpqrs
A=bcde A! m@1 n@4 B=pr/s m@- m@1 A=dbc A! A=bcde A! B!|bcde,bmcde,bmcdne,bcdne,bmcdne,mdnbc,mnbcde,mnbcdeprs
A%de A! A%acde m@- m@5 A! A%bcda B%qs B! A!|de,de,dem,acmde,acmdeqs,bcmdaqs
A=abd A! A=bcde m@2 A=bdac A=ace A! B=qps B!|abd,abmd,amce,amceqps
A=acde A! B=pqst B! B=tqps m@1 B!|acde,acdepqst,amcdepqst,amcdetqps
A=abcde A! m@3 m@- A=abc B%qs B%pqr A! B!|abcde,abcmde,abcde,abc,abcpqr
A%abd A! n@5 A%edca B%sq n@4 B! B~ a@6 A!|abd,abdn,abdn,abdnsq,abdn,bdna,dcnea
A%abcd A! m@- m@4 A%abde c> m@3 A!|abcd,abcd,abcdm,abdm,abdm,abem
A=bc A! A=ac m@6 B=prtq A=bec A! B!|bc,bcm,becm,becmprtq
A=abcde A! A=cad A=ed m@1 A! B%sq B! B%pqr B! A=abde B%psq A! B!|abcde,ambcde,med,medsq,medpqr,mabdpqre,mabdpsqe
A=abcd A! B%prt B! A=cda m@1 A!|abcd,abcdprt,ambcdprt,mcdprta
A=acd A! A=edb A! n@3 A=aec A!|acd,edb,edbn,aenc
A%ade A! A%ade A%dea A! B=pqt A%bcd A! B!|ade,dea,bcd,bcdpqt
A=b A! B=_/pqrt B=pqt/_ A=ae m@0 B! B~ n@1 A!|b,mb,mbpqt,mb,mnb,mnae
A=bcd A! n@- n@- B=qt m@4 A=abde A=abce B! B?pqt A=dcb A! B!|bcd,bcd,bcd,bcdm,bcdmqt,dmqtcb,dmcb
A%ce A! B=- n@7 B! B=rst n@- B=pqrst B!|ce,cen,cen,ce,cepqrst
A=abcde A! A=b n@- B=rq A! m@0 n@6 B! B=pqs A=bc B! A!|abcde,abcde,b,mb,mbn,mbnrq,mbnpqs,mbnpqsc
A%acb A! B=trqs A%abcde n@- B! A%ace n@- A%ace b@5 B=pqrt A! B!|acb,acb,acbtrqs,acbtrqs,actrqbs,actrqes,acpqert
A=bcae A! A=adb B=rspqt n@- B=spqt n@8 n@4 n@0 A! B!|bcae,bcae,bcaen,bcaen,nbcae,nadb,nadbspqt
A=abce A! B=pqs A=abde B! A=deac A! B=pqst q> m@4 B!|abce,abcepqs,depqsac,depsac,depsmac,depsmact
A%c A! A%bcead A! A%abcd A! m@5 B%rts B!|c,bcead,abcd,abcdm,abcdmrts
A=da A! A=abcde A!|da,abcde
A=bcde A! n@8 B%pqrst A=ecda A! B!|bcde,bcden,encda,encdapqrst
A=abce A! n@3 B?qrst n@7 A=acde n@- B! A!|abce,abcne,abcen,abce,abce,acde
A%abde A! A%dc A%abd B%qst B! m@1 n@4 n@0 A%bd A!|abde,abdeqst,ambdeqst,ambdneqst,nambdeqst,nbmdqst
A=abcd A! m@- n@2|abcd,abcd,abncd
A=eda A! B=prt A=bc B=rs A! B!|eda,bc,bcrs
A%cae A! A%ea B=pqrst B! B~ A!|cae,caepqrst,cae,ea
A=dca A! m@- B=qtsr B=rs A=cdb B=pqt A! B!|dca,dca,cdb,cdbpqt
A=abe A! A=abcde m@8 A! m@7|abe,abem,abcdem,abcdem
A=abcd A! A=dcb A! n@7 m@- m@1 m@4 A=baec A!|abcd,dcb,dcbn,dcbn,dmcbn,dcbnm,bnmaec
A=ca A! n@7 m@3 n@- B=tpsr B!|ca,can,canm,cam,camtpsr
A%de A! A%abc B=- m@0 B! B=pqrs A! B!|de,mde,mde,mabc,mabcpqrs
A=ebcda A! B%pqrs A=ace m@1 B! A!|ebcda,embcda,embcdapqrs,mapqrsce
A=bace A! B=pst B=- A=cbe B! m@4 m@1 A! m@0 B=- B=- B!|bace,bace,bacem,bmace,mcbe,mcbe,mcbe
A=beac A! n@3 A=abcde B%qst B! A!|beac,beanc,beancqst,anbcqstde
A=ab A! B=trsqp/_ A=be A! B! m@5 n@7|ab,be,betrsqp,betrsmqp,betrsmqnp
A=abd A! B=- m@6 B=tp/qr A=bcde A! A=abcde m@7 A! B!|abd,abdm,bcdme,bcdem,abcdem,abcdemtpqr
A%ad A! B=tqp m@5 B! n@0 n@-|ad,adm,admtqp,nadmtqp,admtqp
A=aed A! B=pqt A=aeb n@3 m@5 m@5 A! B!|aed,aedn,aednm,aednm,aenmb,aenmbpqt
A%deb A! A%bce m@7 A! n@- n@1 A%abe B%pqrs B! A!|deb,debm,bcem,bcem,bncem,bncempqrs,anbempqrs
A=acde A! B=_/qtrsp m@8 n@1 B! A=ace A=ace A!|acde,acdem,ancdem,ancdemqtrsp,ancemqtrsp
A=cba A! m@1 n@- A=bcda A!|cba,cmba,cmba,mbcda
A=ad A! m@- A=bed n@1 B%rt A! n@- A=ab A=acde A! B!|ad,ad,and,nbed,bed,acde,acdert
A%bcde A! B=_/prt A%ebac A%dca m@- m@4 B! m@- A!|bcde,bcde,bcdem,bcdemprt,bcdeprt,dcaprt
A=eba A! A=eb n@- B=pqt A=ecd B! B=sp B! A!|eba,eba,ebapqt,ebasp,espcd
A=bcde A! B%rst B! B%rt B%prst A=bc A! B!|bcde,bcderst,bcrst,bcprst
A=aeb A! A=abcd m@8 A! B?pqr B!|aeb,aebm,abmcd,abmcd
A=ade A! A=aebc B=q/rst B=pqr/st A! B=- B=pr/st B! B=q/st B!|ade,aebc,aebcprst,aebcstq
A=bde A! B=rqtp A=dbce A! A=bcea A! B!|bde,dbce,bcea,bcearqtp
A=bcdae A! n@- A=abcd n@8 A! A=bde A! A=abcde A!|bcdae,bcdae,bcdaen,anbcd,nbde,nabcde
A=dbcae A! B=- m@- m@7 A=bcde a@8 A! A=cb A=cae A! B!|dbcae,dbcae,dbcaem,dbcema,bcdem,caem,caem
A=bcde A! A=ea A=acd A! m@6|bcde,acd,acdm
A=acd A! n@4 A=abcde n@- B%r B! A! A=eacb m@1 A!|acd,acdn,acd,acdr,abcdre,ambcdre,mreacb
A=acde A! A=ae m@6 m@2 m@6 A!|acde,acdem,acmde,acdem,aem
A%bdcea A! n@- A%deca m@- A!|bdcea,bdcea,bdcea,deca
A%ecab A! B=prst m@6 B=pqst A%dcea e> B! A!|ecab,ecabm,cabm,cabmpqst,ceampqst
A=ecd A! A=d A=baedc n@- A!|ecd,ecd,baedc
A=abce A! B=qt B! A=ecda A=d m@3 A! B=pqt m@2 A=b n@2 B! A!|abce,abceqt,abcmeqt,mqtd,qtmd,qtnmd,pqtnmd,pqtnmb
A=ae A! A=abc m@2 B=pr a> B! B=rt B! A!|ae,aem,em,empr,emrt,mrtbc
A=ea A! B=qp/t m@3 n@0 A=daecb B=_/pqrst A! B!|ea,eam,neam,ndamecb,ndamecbpqrst
A%abcd A! A%ace A%abcde a@8 a> n@1 B%tspq B%qs A%edc n@0 B! A!|abcd,bcda,bcd,bncd,nbcd,nbcdqs,ndcqs
A%ceba A! A%bde n@- B=pq/rs B=pqr/_ A! B!|ceba,ceba,bde,bdepqr
A=acd A! m@2 m@0 B%qrt A=abcde A! B!|acd,acmd,macd,mabcde,mabcdeqrt
A=abce A! m@- n@- m@- B?pstq B!|abce,abce,abce,abce,abce
A%cade A! B=pq A%ab B! A!|cade,cadepq,abpq
A=acde A! A=abde B=qs a> A! B!|acde,cde,bde,bdeqs
A=caeb A! B=qts/_ m@3 B!|caeb,caemb,caembqts
A=ecbd A! m@2 B=rspt A=cead m@2 A! n@0 B=prst A=cd A! B!|ecbd,ecmbd,ecmbd,cmead,ncmead,ncmd,ncmdprst
A%abce A! B=prs B! B=psrqt m@6 A%d A! B!|abce,abceprs,abceprms,dprms,dpmsrqt
A=abcde A! m@6 B=pqs/t B!|abcde,abcdem,abcdempqst
A=dcb A! B=rp/s n@1 B=rsp/t A=dcb n@0 A! B!|dcb,dncb,ndcb,ndcb,ndcbrspt
A=abcde A! B=psqr B=p n@3 m@4 B!|abcde,abcnde,abcnmde,abcnmdep
A=ebacd A! A=abd d@6 m@- m@3 A! n@- B=_/ps A=eacb B=p/t B! A!|ebacd,ebacd,ebacd,ebamcd,ambd,ambd,ambdpt,eamcbpt
A=abcde A! m@1 n@8 n@1 A=bcde A!|abcde,ambcde,ambcden,anmbcde,nmbcde
A=dea A! n@7 m@-|dea,dean,dean
A%dcba A! B=pqrs B! A%cd A! n@6 A%da B=pqrs A! B!|dcba,dcbapqrs,cdpqrs,cdpqrsn,dapqrsn,dapqrsn
A=abcde A! A=cde A! A=bcd B%rqs B! A!|abcde,cde,cderqs,bcdrqs
A=ca A! B=tr n@3 B! B=pqrst B!|ca,can,cantr,canpqrst
A=c A! B?pr n@6 A=abde m@4 B%pqrs m@4 A! B%pqrt B!|c,cn,cnm,cnm,nmabde,nmabdepqrt
A=d A! m@2 m@- B=pqrst A=eadc m@2 A=abe A=bec A! B!|d,dm,d,dm,mbec,mbecpqrst
A=abcd A! A=a n@- A!|abcd,abcd,a
A=bcd A! A=abce A! A=cae A!|bcd,abce,cae
A=dcb A! n@5 A=dec A=acde A!|dcb,dcbn,acnde
A=abcd A! m@1 B%ptqr A=bade A! B!|abcd,ambcd,mbade,mbadeptqr
A%bcdea A! m@3 m@5 A%abed B%sprq c> n@3 B! A!|bcdea,bcdmea,bcdeam,bdeam,bdenam,bdenamsprq,aednmsprq
A=aceb A! A=bde A! B%tq B%p A=ec m@- A! A=cde B%pst B! B%pqst A! B!|aceb,bde,bde,ec,ecpst,cpstde,cpqsdet
A=de A! B?qrstp A=debc B! A!|de,de,debc
A=abc A! n@5 A=bad B=pqrst/_ n@8 A=aedb A! B!|abc,abcn,abcn,aedbn,aedbnpqrst
A=d A! B=_/qprs A=abcde n@3 B=qsp/rt B! n@1 n@6 A! A=abce A!|d,dn,dnqsprt,dnqsprt,dqsprtn,abcdqsprtne,abcqsprtne
A=dba A! A=bed m@0 A! n@8 m@4 A=bcd A!|dba,mdba,mbed,mbedn,bednm,bcdnm
A=daec A! B=pqrt n@4 B! A=bde B=pqrst B=pqrs n@- n@- B! A!|daec,daecn,daecnpqrt,daecpqrt,daecpqrt,daecpqrs,bdepqrs
A=bde A! A=bcde m@1 e@7 B=s A! n@- A=bde B=pqr n@- B! n@1 A!|bde,bmde,bmde,bmcde,bmcde,bmcde,bmcdepqr,bnmcdepqr,bnmdepqr
A=abce A! B=- A=cbdae B=- B! n@- B~ m@8 A!|abce,abce,abce,abce,abcem,cbdaem
A=bad A! n@0 n@7 B=t/qr n@5 B=p/s B! m@2 B=tp/r B~|bad,nbad,badn,badn,badnps,bamdnps,bamdn
A%cd A! B%pqrst A%abcd B! A!|cd,cdpqrst,abpqrstcd
A%ae A! B=rp A%bce m@2 n@2 B! e@7 m@2 B=pst A! B!|ae,aem,aenm,aenmrp,anmrpe,anmrpe,bnmrpce,bnmpcest
A=abcde A! n@- B=qrs B! B?qrst B! A=da A!|abcde,abcde,abcdeqrs,abcde,da
A=ecdab A! B=_/qt n@2 B! A=bde A! A=bcde m@5 B=pr/st A! B!|ecdab,ecndab,ecndabqt,nbqtde,nbqtdme,nbqtcdme,nbstcdmepr
A%abce A! n@7 n@7 n@8 A%ae A!|abce,abcen,abcen,abcen,aen
A%eacbd A! n@- A%bcde A! A%bad B%sp B! A!|eacbd,eacbd,bcde,bcdesp,badsp
A%ace A! A%bec n@7 B=pqrt n@4 B! A!|ace,acen,acen,acenpqrt,becnpqrt
A%cedb A! A%dbcea m@- A! A%abde B%prs B! A!|cedb,cedb,dbcea,dbceaprs,abdeprs
A%dea A! m@8 B%rtqp B! m@5 A%abcd B%pr A! B!|dea,deam,deamrtqp,deartmqp,abcrtmqpd,abcprmd
A=abc A! B%prt B! A=bde B%qrst r@3 B%tpsq A! p@3 B!|abc,abcprt,abcrpt,brptde,brtpde,bpstdeq
A=cda A! A=abcde A! B=qst B! B~ n@1|cda,abcde,abcdeqst,abcde,anbcde
A%cdb A! A%cabd A! n@6 B=_ A%de A! B! n@-|cdb,cabd,cabdn,den,den,de
A=abc A! B%rspq n@- A=edab A! B! A=bdc m@3 A!|abc,abc,edab,edabrspq,edambrspq,mbrspqdc
A%dacb A! B=q A%eab m@3 A! m@6 B!|dacb,dacmb,eabm,eabm,eabmq
A%ad A! A%bdce A%baec B=qr/st B=q/_ A! B!|ad,baec,baecq
A%acdbe A! m@5 B=_/rpst A%ecab A%cab m@1 B=p/qst A! B!|acdbe,acdbem,amcdbe,cmab,cmabpqst
A=beadc A! B=- n@- A=bcde m@4 B! B~ A!|beadc,beadc,beadmc,beadmc,beadmc,bmcde
A%debca A! A%acd n@4 B%pqt A! n@6 m@8 B!|debca,debcna,acdn,acdn,acdnm,acdnmpqt
A=eda A! m@0 A=ceb B=qsrp A! A=aed A! B!|eda,meda,mceb,maed,maedqsrp
A=abcde A! m@8 A=dcba B=trq/sp A=e n@0 m@1 B! A!|abcde,abcdem,nabcdem,nmabcde,nmabcdetrqsp,nmetrqsp
A=db A! B=rstpq B! m@- A=cead A!|db,dbrstpq,dbrstpq,ceadrstpq
A=a A! m@- A=abcd B=qpst n@1 B! A!|a,a,an,anqpst,anqpstbcd
A=debc A! B=prst A=bedca B=qrst n@7 B! m@6 n@7 A!|debc,debcn,debcnqrst,debcnqmrst,debcqmrnst,bedcqmrnsta
A=abcde A! A=bde B=_/qrts A=abcd B! d@1 m@3 A! B=pqs/t B=_/ps B!|abcde,abcdeqrts,adbceqrts,adbmceqrts,adbmcqrts,adbmcps
A=ae A! m@3 A=be n@- n@3 A!|ae,aem,aem,aemn,bemn
A=abce A! n@1 A=abce A!|abce,anbce,anbce
A%abce A! B=qt m@- B=pqrst A%ac A! B!|abce,abce,ac,acpqrst
A=abce A! B%sp m@4 A=dea B! A!|abce,abcem,abcemsp,demspa
A=abcde A! B%pr A=debc B! A! B~|abcde,abcdepr,deprbc,debc
A=edb A! A=abc n@6 m@7 n@5 A! B=prs B! n@3 B=rqtp A=ad m@1 B! A!|edb,edbn,edbnm,edbmn,abmnc,abmncprs,abmncprs,ambncprs,ambncrqtp,amnrqtpd
A=bcd A! A=cae A! B%pqrt A=ced B%rst A! B!|bcd,cae,ced,cedrst
A=cdeb A! B=qs B! m@4 A=aec B=qrst n@1 A=acd n@- n@2 B! A!|cdeb,cdebqs,cdebmqs,cndebmqs,cdebmqs,cdnebmqs,cdnebmqrst,acdnmqrst
A=dae A! B=- A=abce A=e B! B=_/spq B?tqs A! n@7 m@6 B!|dae,dae,e,en,enm,enm
A%ab A! n@6 n@2 B=qrst A%abd A! B!|ab,abn,abn,abnd,abndqrst
A=ce A! n@- n@8 B=pqst A=ec A! B!|ce,ce,cen,enc,encpqst
A%abc A! m@- B=_/rst B!|abc,abc,abcrst
A%bde A! n@2 m@2 B=qps B!|bde,bdne,bdmne,bdmneqps
A=bc A! n@4 B=t/pqsr n@5 A=dbca A! B!|bc,bcn,bcn,dbcna,dbcnatpqsr
A=bc A! m@8 B=prst A=dabc m@8 B! A!|bc,bcm,bcm,bcmprst,dabcmprst
A=abd A! A=be B=rt B! A=abcd A!|abd,abdrt,abcdrt
A%aecb A! B%prst m@- B!|aecb,aecb,aecbprst
A=abcde A! B=qprt m@2 B! B=pqrst B! B=psr B!|abcde,abmcde,abmcdeqprt,abmcdepqrst,abmcdepsr
A=eabcd A! A=ae B=ts B! B=ptsqr B~ A=dbca A!|eabcd,eabcdts,eabcd,dbca
A=bed A! m@2 A=abce A=ac A!|bed,bemd,mac
A=e A! A=bde A! A=acd B?sqpt B%qst B! m@7 n@4 A!|e,bde,bdeqst,bdeqstm,bdeqnstm,acdqnstm
A%acde A! m@- A%deac B?sp n@6 n@- B! A!|acde,acde,acden,acde,acde,deac
A=acd A! m@- B%pq B! A=abcd n@5 B~ A!|acd,acd,acdpq,acdpqn,acdn,abcdn
A=ebacd A! n@8 B=rps A=db B! d> B=sqrt B! n@- m@0 A!|ebacd,ebacdn,ebacdnrps,ebacnrps,ebacnsqrt,ebacsqrt,mebacsqrt,msqrtb
A=abcde A! B=pqrst n@3 m@- B! B=qstr B!|abcde,abcnde,abcnde,abcndepqrst,abcndeqstr
A=dcb A! B=p/qs m@1 A=bec B=pq/r n@- A! A=cebd B! A!|dcb,dmcb,dmcb,mbec,mbecpqr,mcpqrebd
A%acde A! n@2 n@- B%pr A%abe m@7 A! m@5 m@3 n@4 B!|acde,acnde,acde,acdem,abem,abem,abem,abemn,abemnpr
A=ad A! B=pqrst B=pt m@3 B! n@6 A=ade B=pqrt n@2 B! m@3 A!|ad,adm,admpt,admptn,adnmpt,adnmpqrt,adnmpqrt,adnmpqrte
A=b A! n@0 A=bdc A=abde A=abcde B=qrt A! n@5 B!|b,nb,nabcde,abcden,abcdenqrt
A%adebc A! B?p B! A%dbce B~ A%d A!|adebc,adebc,adebc,d
A=aec A! B=pq/r A=ea c@8 B=pqrs/t m@7 B! m@7 a> A!|aec,aec,aecm,aecmpqrst,aecpqrsmt,ecpqrsmt,epqrsmta
A=ce A! B=pqtsr B! n@0 A=abde B=rt B! B=p A! A=bcd B~ A!|ce,cepqtsr,ncepqtsr,ncert,nabdert,nabde,nbcd
A=ead A! n@8 B=rtsqp A=dcba B=qp B! B=ts n@4 A! B!|ead,eadn,eadnqp,eadqnp,dqnpcba,dncbats
A=ce A! A=cbda A! A=abe m@0 m@5 A! A=abde n@0 A!|ce,cbda,mcbda,cbdam,ambe,nambe,nambde
A=acd A! B=q/pr A=ac B! B=rs/_ n@6 A=bcde A! B! B=s/t n@- B!|acd,acdqpr,acdqprn,bcdqprne,bcdners,bcders,bcdest
A=cabd A! m@5 n@2 A=abc B=pr/s B! B=pq/t A! B~ n@-|cabd,cabdm,canbdm,canbdmprs,anbmprsc,anbmc,abmc
A=bdc A! B?st B=- B! n@- n@2 B?qpsr A=abdc A! B!|bdc,bdc,bdc,bdnc,abdnc,abdnc
A=abce A! A=bde c@1 A=cb A! B=p/qst B!|abce,acbe,cb,cbpqst
A=bcde A! B=rt B=pqrst A=abc m@6 n@2 B! A! B=rs B!|bcde,bcdem,bcndem,bcndempqrst,abcnmpqrst,abcnmrs
A=acde A! B=pq n@2 A=abcde A! B!|acde,acnde,abcnde,abcndepq
A%d A! m@8 m@3 A%eba B%prq A%ade n@5 m@- B?spq n@- A! B!|d,dm,dm,dmn,dn,d,ade,ade
A%abcde A! A%abce A! n@- A%caeb A! B=ts B!|abcde,abce,abce,caeb,caebts
A=bde A! B=srt B=pst A=bdeac n@4 B! A!|bde,bden,bdenpst,bdenpstac
A%abcd A! B=_/pqrst m@4 B=- B! B=pq/rst B! n@- A%abd B=pqr/st A! B!|abcd,abcdm,abcdm,abcdmpqrst,abcdmpqrst,abdmpqrst,abdmpqstr
A=ab A! m@7 B=qr/pst n@8 n@6 B! n@1 n@6|ab,abm,abmn,abmn,abmnqrpst,anbmqrpst,abmqrpnst
A%dc A! B%sqtpr B! n@5 B~ A%abc d@6 A%bedca n@2 A!|dc,dcsqtpr,dcsqtnpr,dcn,cnd,cdn,ebndca
A=dcea A! A=dce a@5 B=pqr/st m@5 B! A!|dcea,dcea,dceam,dceampqrst,dcempqrst
A=cda A! m@4 A=dcab d@4 A!|cda,cdam,camd,camdb
A=dcbe A! n@- A=abde n@8 A=abce A=cda B=_/pqrst B! A!|dcbe,dcbe,dcben,dcbenpqrst,cnpqrstda
A=bc A! B=prst B! m@2 B=pqst B! B=tp B!|bc,bcprst,bcmprst,bcmpqst,bcmtp
A=acde A! m@- m@6 n@- A=abcde a> A!|acde,acde,acdem,acdem,cdem,bcdem
A=bde A! A=bcae B%pqt A=baedc n@2 A! B!|bde,bdne,bnaedc,bnaedcpqt
A=dcbe A! B=s/rt B! m@0 A=be A!|dcbe,dcbesrt,mdcbesrt,mbesrt
A=abce A! B=qprs A=bed A! B! B=rsqt B!|abce,bed,bedqprs,bedrsqt
A=aedb A! A=dceba A=cde b@4 B=psrq/t B=_/qrs A=abcd n@1 a@2 n@6 A! B!|aedb,aedb,anedb,neadb,eadbn,abncd,abncdqrs
A=cadb A! A=bdace B%pqrst A=ceb A=bcde B! A!|cadb,cadbpqrst,bpqrstcde
A%bced A! B=prt n@8 B! n@6 A%ea m@3 A!|bced,bcedn,bcednprt,bcedprnt,bcemdprnt,eamprnt
A=abcd A! A=cebad B=pqrst B=rt B! A! m@6 A=bd A!|abcd,abcdrt,cebadrt,cebadrmt,bdrmt
A=bc A! A=eabc A! B=pqrst B!|bc,eabc,eabcpqrst
A=ace A! B=rq B! A=caed A!|ace,acerq,caerqd
A%bcde A! A%abcde B%tqp A! A%acbde e> A! m@2 A%ecadb B! A!|bcde,abcde,abcd,acbd,acmbd,acmbdtqp,ecmadtqp
A=abcde A! A=bd n@0 n@2 B=_/rpt m@4 m@- n@- m@- B! B=str/_ A! B!|abcde,nabcde,abncde,abncmde,abncde,abcde,abcde,abcderpt,bdrpt,bdstr
A%cab A! B=rtqsp B! B=rpts n@1 B!|cab,cabrtqsp,cnabrtqsp,cnabrpts
A=dab A! B=qrtps A=abc B! A! B=- A=be A! B!|dab,dabqrtps,abqrtpsc,bqrtpse,be
A=ac A! m@8 A=cde B=pqrst B! m@5 A!|ac,acm,acmpqrst,acpqrmst,cpqrmstde
A=cde A! A=abed A! B=tprq B! B=tq n@1 n@8 B! A=bcde A!|cde,abed,abedtprq,anbedtprq,abedtprqn,abedtqn,bcdtqne
A=abcde A! A=aecd A! B%rstpq A=caeb m@8 n@3 B%pr B! A!|abcde,aecd,aecdm,aecndm,aecndmpr,cnmpraeb
A%abde A! A%bde B=prt A! B! m@1 n@- B=rtqp t@1 B!|abde,bde,bdeprt,bmdeprt,bmdeprt,btmdepr,btmderqp
A%be A! B%tsrp n@7 B! n@3 n@- m@1 A%de B%qtr n@6 B! A!|be,ben,bentsrp,betnsrp,betsrp,bmetsrp,bmetsrnp,bmeqtrn,dmeqtrn
A=bcda A! B%pqrst B! B~|bcda,bcdapqrst,bcda
A=abde A! m@2 A=ae n@4 a> m@- B%pqrt m@3 A! B!|abde,abmde,abmdne,bmdne,bdne,bdnme,nme,nmepqrt
A=abde A! m@6 A=abcd n@6 A! B=- B!|abde,abdem,abdemn,abcdmn,abcdmn
A=abcde A! B=prst B! B=ps B?qpsrt B! A=cda A! B~|abcde,abcdeprst,abcde,cda,cda
A%dbca A! m@- A%bade B=pqrst A! n@8 A%cabe B! a> A!|dbca,dbca,bade,baden,badenpqrst,bdenpqrst,cbenpqrst
A=abd A! n@- A=bde B=stpqr m@8 a@5 B! A!|abd,abd,abdm,bdma,bdmastpqr,bdmstpqre
A=caeb A! m@8 B%trs B! B%qrst B!|caeb,caebm,caebmtrs,caebmqrst
A=ace A! B=- n@- B!|ace,ace,ace
A=bcde A! n@2 n@- n@6 m@3|bcde,bcnde,bcde,bcden,bcdmen
A=acde A! A=dcabe A=eacdb e> B=pqs B! m@5 A!|acde,acd,acdpqs,acdpqms,pqmsacdb
A%acde A! A%abcde A! A%abce n@8 A%eba B=pqrt m@0 A! A%adeb A! B!|acde,abcde,abcden,mabcden,meban,madenb,madenbpqrt
A=aeb A! A=eda B%pt A=ae m@7 A! A=aecd A=ebac B! B%qrt A! B!|aeb,aebm,aem,aempt,emptbac,emqrbact
A%ae A! A%aebcd B?p A! B!|ae,aebcd,aebcd
A=ab A! A=deb B=t/rqs B! n@3 A!|ab,abtrqs,abtnrqs,debtnrqs
A%eadc A! m@0 B%pqrst B! A%abde B%pqrs A! B!|eadc,meadc,meadcpqrst,mabdepqrst,mabdepqrs
A%dba A! n@0 B%pqst n@- n@- B! m@4 n@5|dba,ndba,dba,dba,dbapqst,dbapmqst,dbapmnqst
A%abecd A! A%bed A! A%abe n@8 d@0 e@1 m@3 n@- b> A!|abecd,bed,bedn,dben,debn,debmn,debm,dem,ebm
A=acde A! B=rst/_ A=bd n@- m@4 B! A!|acde,acde,acdem,acdemrst,bdmrst
A=caebd A! m@3 B=_/rs B!|caebd,caembd,caembdrs
A=ace A! B?tsqp A=ebdac n@- B=ps/t B! A!|ace,ace,acepst,epstbdac
A=bce A! B=_/ptr A=deca A! A=cbdae B! A!|bce,deca,decaptr,cbdaptre
A=abcde A! n@- A=cab B=pqrst m@4 A! B!|abcde,abcde,abcdme,cmab,cmabpqrst
A%abcd A! m@7 B%pqstr B! B%pqrs m@4 A%abc A%bce A! B!|abcd,abcdm,abcdmpqstr,abcdmpqstr,bcempqstr,bcempqrs
A=abce A! A=bdce A! B?qrst n@7 B! m@1 B~ A=cbd m@6 A!|abce,bdce,bdcen,bdcen,bmdcen,bmdcen,bdcenm,cnmbd
A%ea A! m@0 A%adce A! A%abcde m@- B=p B! n@- n@- A!|ea,mea,madce,adce,adcep,adcep,adcep,abcdpe
A=bcd A! B=pqr B! B=pqt B=prt B!|bcd,bcdpqr,bcdprt
A=bde A! B%psqrt B! B%stpqr B! B%pqrst m@6 t@3 n@- m@0 B!|bde,bdepsqrt,bdestpqr,bdestpmqr,bdetspmqr,bdetspmqr,mbdetspqr,mbdeqprst
A=daebc A! A=ce B=- B=pqrs B=- A! m@7 B!|daebc,ce,cem,cem
A=dca A! A=abd n@7 m@- A=ace A! B=qtp B!|dca,dcan,dcan,ance,anceqtp
A%cde A! n@- m@8 A%ac A%bead A!|cde,cde,cdem,beamd
A=dba A! A=abd B%qrst n@- n@0 B! A=abcde n@1 A!|dba,dba,ndba,ndbaqrst,dnbaqrst,naqrstbcde
A=bde A! A=be A=cba B=- m@- b@7 n@7 m@- B! A!|bde,bde,deb,debn,debn,debn,cbna
A%acde A! m@4 B=- n@- B! n@4 m@6 m@- m@0|acde,acdem,acdem,acdem,acdenm,acdenm,acden,macden
A%acde A! m@8 B=qp B! A%cde A%ae A! B=rpqt B! A%ceba A!|acde,acdem,acdemqp,aemqp,aemrpqt,cemrpqtba
A%bd A! n@2 m@2 m@7 B=pqrt A%daebc A! n@- B!|bd,bdn,bdmn,bdnm,danmebc,damebc,damebcpqrt
A=eba A! n@5 B?pqrt m@- A=abe B! A!|eba,eban,eban,eban,anbe
A%dceb A! A%ce e@2 n@7 B=rst A%eba A! B=pqs B!|dceb,dceb,dcebn,eban,ebanpqs
A%abcde A! A%dcb A! A%abce m@7 m@2 B=- A! A%abce B=prst B! A!|abcde,dcb,dcbm,dcmb,abmce,abmceprst,abmceprst
A=abcde A! m@3 B=pqrst A=eadc n@1 m@5 B! A=acde A!|abcde,abcmde,anbcmde,anbcdme,anbcdmepqrst,ancdmepqrst
A=bcde A! m@1 A=aeb m@2 B=_/pr B! A!|bcde,bmcde,bcmde,bcmdepr,maeprb
A%ecdb A! A%ade n@- B?pqs A! A%dabce A! A%acde B! A!|ecdb,ecdb,ade,dabce,dabce,acde
A=abed A! A=bcd m@- B=ps/q n@0 A=abd m@7 B! A!|abed,abed,nabed,nabedm,nabedmpsq,nabdmpsq
A=de A! A=ab n@4 B=pqr B=pqt B! A!|de,den,denpqt,npqtab
A=bce A! A=cde B=- m@0 B=- n@- A! B!|bce,mbce,mbce,mcde,mcde
A=eab A! n@3 n@- n@- n@0 m@6 A=abc B=pqsr B! A=e A!|eab,eabn,eab,eab,neab,neabm,neabmpqsr,nempqsr
A=dab A! A=bcd A! m@4 n@2 m@- B=t/_ n@7 A=bd A! B!|dab,bcd,bcdm,bcndm,bcnd,bcdn,bdn,bdnt
A=bce A! A=ed m@5 A=abce A! B%qrs B! A=becd A!|bce,bcem,abcem,abcemqrs,bemqrscd
A%ade A! A%b n@- B=_/trp A! B! B=tr/p A%ecbd B! A!|ade,ade,b,btrp,bptr,eptrcbd
A=abcd A! B%pst A=abde B! A! B%prt A=eab B%qprt n@4 A! B!|abcd,abcdpst,abdpste,abdpnste,pnsteab,qnpreabt
A=cab A! A=cdba n@3 m@- A! n@5 n@7 B=str B!|cab,cabn,cabn,cdbna,cdban,cdban,cdbanstr
A%ae A! A%adb e@0 A! A%dcba B=rs/t A! B!|ae,ea,dab,cdba,cdbarst
A%abd A! A%dbe n@- a> A!|abd,abd,bd,be
A=ade A! B=- B! m@5 n@0 m@7 m@1 B=pqsr/t A=bec A! B!|ade,ade,adem,nadem,nadem,nmade,nmbec,nmbecpqsrt
A=ed A! m@4 B%trsp B%pqrst B!|ed,edm,edmpqrst
A=bcde A! B?pt n@2 B! m@4 B=pqrst B=pqrst B~|bcde,bcnde,bcnde,bcndme,bcndme
A=ae A! A=ae B%tr A! A=bcd B%qrst A! B! B%tqsp B~|ae,ae,bcd,bcdqrst,bcd
A=ad A! B=rqt B! n@7 B=tsq n@8 n@6 B~ A=dace n@6 A!|ad,adrqt,adrqtn,adrqtn,adrqtn,adn,adn,dnace
A=ae A! m@0 B=- A=dabc A=abde A! A=ad A! m@- B!|ae,mae,mabde,mad,ad,ad
A%bc A! A%ade m@5 B=pqrst B! A!|bc,bcm,bcmpqrst,admpqrste
A=bce A! B=- B=pqr/_ B! B=_/st A=bd B! A! A=acde A!|bce,bcepqr,bcest,bstd,stacde
A=dabe A! n@8 n@4 n@1 A=cbe B=rqt m@5 B! A!|dabe,daben,daben,dnabe,dnabem,dnabemrqt,ncbemrqt
A=dba A! B=qst/_ B=_/r A=ad B! m@2 B=s/t m@- A! B!|dba,dbar,dbmar,dbar,ard,adst
A%ea A! n@- A%bec m@- m@- A%cba A!|ea,ea,ea,ea,cba
A=ade A! n@1 B%pqrst A=eabd B! B%qrt B! A!|ade,ande,andepqrst,andeqrt,neqrtabd
A=edacb A! B=ptsr n@- A=abe B! A! n@0 B=tqrs A=e A! B!|edacb,edacb,edacbptsr,abptsre,nabptsre,nptsre,ntqres
A%dae A! A%acde A%abd A!|dae,abd
A=d A! A=ab n@6 A! n@4 m@0 A=ab B%prq A! B!|d,dn,nab,abn,mabn,mabn,mabnprq
A=abce A! A=bcde A! A=acde n@5 e@6 A! A=abcde A=e A!|abce,bcde,bcden,bcdne,acdne,ne
A=bce A! m@0 B=- A=bcde m@5 B=_/qrst m@1 n@8 B! A!|bce,mbce,bcem,bmce,bmcen,bmcenqrst,bmcdenqrst
A=ceba A! B%pqst m@1 A=cde A=_ m@1 n@- A=ec A=abce A! B!|ceba,cmeba,cmeba,cmeba,mabce,mabcepqst
A%cdab A! A%bd m@- B=sq/pt A! A%aedb A! B!|cdab,cdab,bd,aedb,aedbsqpt
A=abce A! n@1 A=abcde B%pqst m@2 A! B!|abce,anbce,anmbce,anmbcde,anmbcdepqst
A=ebca A! A=ba A! n@2 A=bde A!|ebca,ba,ban,bnde
A=ae A! B%prst A=abde a> B! A!|ae,e,eprst,bdeprst
A=ace A! A=cad B=rsqt n@- m@6 n@5 B! n@5 B=rtps m@0 B! A!|ace,ace,acem,acemn,acemnrsqt,acemrnsqt,macernsqt,macerntps,mcrntpsad
A=abcd A! A=bdaec m@8 B=qprs n@8 A! B!|abcd,abcdm,abcdmn,bdmnaec,bdmnaecqprs
A%badc A! A%ac B=pqs/_ n@2 n@1 m@- B! B=_/qst B! A!|badc,bandc,bnadc,bnadc,bnadcpqs,bnadcqst,ancqst
A=abe A! B%pqr B! A=abd A!|abe,abepqr,abpqrd
A=bcd A! m@4 m@- m@2 B%pqst A=bcaed A! B%qsr B! A=abcde A!|bcd,bcdm,bcd,bcmd,bcmaed,bcmaedqsr,mabcdqsre
A=bce A! n@3 A=ace n@6 c@1 B=p/q A! B!|bce,bcen,bcen,bcen,acen,acenpq
A=abcde A! B%pqsr A=abde n@8 n@- A! n@- B!|abcde,abcden,abcde,abde,abde,abdepqsr
A%ce A! A%ade n@- B=pqrst B?rt B! B=trpq B=t B! A!|ce,ce,ce,cet,adte
A=bea A! A=abcde A! A=abde B=rptq A! m@0 B! m@- m@8|bea,abcde,abde,mabde,mabderptq,abderptq,abderptqm
A%ad A! B=qt A%ace B! A! B=pst A%a A! B!|ad,adqt,acqte,aqt,apst
A=abe A! B%prst n@1 B! B%pqrt B! n@0 m@2 B%pqrst B!|abe,anbe,anbeprst,anbepqrt,nabepqrt,nambepqrt,nambepqrst
A=bde A! A=adbc A! B=tpq A=abcd B! A!|bde,adbc,adbctpq,abctpqd
A=adce A! A=be A! m@5 A=abcd B%pqrs n@1 A! B!|adce,be,bem,bnem,abnmcd,abnmcdpqrs
A=cde A! B=pqrs/_ B! B=q/rtsp A=abcde B! A!|cde,cdepqrs,cdeqrtsp,abcdeqrtsp
A=_ A! A=acde m@- n@- A! A=acdbe A! m@6 A=abe A!|_,_,_,acde,acdbe,acdbem,abem
A%abcde A! B%pqtr n@8 m@- m@- B?srqt n@7 B!|abcde,abcden,abcden,abcden,abcden,abcden
A=eab A! B%qrst A=abcd m@2 e@8 m@4 A! n@3 B! B%rstpq B%tqsp B~|eab,eamb,ambe,abem,abmcd,abmncd,abmncdqrst,abmncd
A=edbc A! B=rst A=dc n@1 n@- n@4 n@- n@3 A! B!|edbc,endbc,edbc,edbcn,edbc,edbnc,dnc,dncrst
A=ceb A! B%prs m@5 A=cbd B%pqst B! A!|ceb,cebm,cebmpqst,cbmpqstd
A=abd A! m@7 B=pqrst n@- n@- A=abc m@4 B! a@0 n@- A!|abd,abdm,abdm,abdm,abdm,abdmpqrst,abdmpqrst,abdmpqrst,abmpqrstc
A=abcde A! A=cde B=qs n@8 m@- A! n@5 B?pqr B!|abcde,abcden,abcden,cden,cden,cden
A%bcd A! A%bcaed A! B=pqst A%da m@3 A%dcb B! A!|bcd,bcaed,bcamed,bcamedpqst,dcbmpqst
A=bce A! A=bcde m@4 A! B=rtps A=aedcb A! A=eda B! n@1 B=qps A! B!|bce,bcem,bcdem,aemdcb,aemdcbrtps,anemdcbrtps,nemdrtpsa,nemdqpsa
A=be A! B=pqrs B! A=acde B=pqs A! B!|be,bepqrs,acdepqrs,acdepqs
A=da A! m@2 n@8 B=psrt n@2 A=abde B! A!|da,dam,damn,danm,danmpsrt,anmpsrtbde
A=aebdc A! B=sq A=bcde m@5 m@4 B! B=pqrst B! A!|aebdc,aebdcm,aebdmc,aebdmcsq,aebdmcpqrst,bmcpqrstde
A%abc A! B=qrs/t A%bcde A! A%aecbd A%edca B! A!|abc,bcde,bcdeqrst,edcaqrst
A%bec A! B=qsp/r B! A%abcde A%eab A%eacdb m@0 n@2 B=r/ts B! B~ A!|bec,becqspr,mbecqspr,mbnecqspr,mbnecrts,mbnec,menacdb
A=bacd A! B=- B! A=bdc B=q/prt B~ A! A=abde b@4 A!|bacd,bacd,bacd,bdc,dcb,dabe
A=eba A! A=aeb A! A=ce A! m@6 m@- A=aec A!|eba,aeb,ce,cem,ce,aec
A=abcde A! n@- A=abde m@1 A=decb B=rps B! A! B=prt B!|abcde,abcde,ambcde,ambcderps,mderpscb,mdepcbrt
A=ade A! B%qrs A=aeb A=ec n@3 A! B!|ade,aden,enc,encqrs
A=abd A! m@7 m@- m@6 B%prst A=bcde B! A!|abd,abdm,abd,abdm,abdmprst,bcdmprste
A=abcd A! A=cd A=cde A! A=abc B=qrs A! B!|abcd,cde,abc,abcqrs
A%ade A! A%cbe A! B?qrt B!|ade,cbe,cbe
A=bad A! m@0 A=abcde B=p/qs A! A=abcde n@0 B! A!|bad,mbad,mabcde,nmabcde,nmabcdepqs,nmabcdepqs
A=baed A! A=dcb B=pqst A! A=abd m@3 A! B! B=- B!|baed,dcb,dcbm,abmd,abmdpqst,abmd
A=be A! n@6 B=tqsrp/_ A=ade A=dbc A! A=abcd n@- n@- B! A!|be,ben,dbnc,dbc,dbc,dbctqsrp,abctqsrpd
A%bad A! n@2 A%cba A! A%e A!|bad,band,cbna,en
A%ec A! B=prs n@0 m@6 n@3 A%bec A! B!|ec,nec,necm,ecmn,bemnc,bemncprs
A=abcd A! B=pts n@8 B! B=qps B! n@2|abcd,abcdn,abcdnpts,abcdnqps,abncdqps
A=da A! B%qt A=cabd A! A=abde B%st B! A!|da,cabd,cabdst,abdste
A%abce A! A%abce A%bde B=sqpr A! B!|abce,bde,bdesqpr
A=de A! m@7 m@- m@- m@- n@2 A=edbac A!|de,dem,de,de,de,den,endbac
A=bcd A! B=pst B! B=prtsq B=strqp B=- A=adb d@6 A! n@8 B!|bcd,bcdpst,bcpstd,pstadb,pstadbn,adbn
A=ab A! A=edbc m@8 B?sp B! B=pqrst n@3 B=stq B! B~ A!|ab,abm,abm,abmn,abmnstq,abmn,edbmnc
A=cda A! A=acdbe A=acb B%tp A! n@3 A=cadb A! B!|cda,acb,acbn,cadbn,cadbntp
A%bde A! B=st B! B=rs B! A%bae B=tqsr A! B!|bde,bdest,bders,baers,baetqsr
A%caeb A! m@6 n@- A%bce m@1 m@1 A!|caeb,caebm,caebm,cmaeb,cmaeb,bmce
A=abcde A! B=sqrpt m@4 B?prst A=ec m@7 B! A!|abcde,abcdme,abcdem,abcdem,emc
A=acde A! n@2 m@8 B%sqrtp B! B%pst A=abcde A=adc B%_ A! B!|acde,acnde,acndem,acndemsqrtp,andmsqrtpc,andmc
A=cdeab A! A=ace B=qrt B! B=pqst A! B!|cdeab,cdeabqrt,aqrtce,apqstce
A=ebca A! B%pqrs B! n@6 m@5 m@- B~|ebca,ebcapqrs,ebcapqnrs,ebcapmqnrs,ebcapqnrs,ebcan
A=abd A! A=acde m@2 m@8 n@1 B=pqr B=qrt B! A!|abd,abmd,abdm,anbdm,anbdmqrt,ancdmqrte
A=abce A! n@3 n@2 A=acd B=q A! A=ceda n@5 B! A!|abce,abcne,abnce,ancd,acdn,acdnq,cednqa
A=abc A! B=tsrq B! B=tsq A=abde B=pqrt B! A!|abc,abctsrq,abcpqrt,abpqrtde
A=ecd A! m@8 n@2 A=ade A=cde B=qr/s m@1 m@- A! B!|ecd,ecdm,ecndm,emcnd,ecnd,cnde,cndeqrs
A=bde A! A=adecb A=abcd B=qrs/t A! B! m@0 A=deb A!|bde,abcd,abcdqrst,mabcdqrst,mdqrsteb
A=deb A! n@4 m@4 A=ce B%qrst A! B!|deb,debn,debnm,cenm,cenmqrst
A%db A! B?qst A%cdeb B! m@3 B=_/pqr B! A!|db,db,dbm,dbmpqr,cdmpqreb
A%adcb A! A%abcde B=q m@4 m@- n@5 n@- A! B=pqr B! n@-|adcb,adcbm,adcb,adcbn,adcb,abcde,abcdepqr,abcdepqr
A=abe A! B%qst B! B%tsq m@3 m@- A=abe A=badc A! B!|abe,abeqst,abemqst,abeqst,bqstadc,btsqadc
A=abde A! B=trp n@5 m@- m@- B!|abde,abden,abden,abden,abdentrp
A%abcde A! B=r/pq A%ec b@3 m@3 m@1 B! A!|abcde,acdbe,acdmbe,amcdbe,amcdberpq,emcrpq
A=dcab A! n@- B=t n@0 A=ceb A! A=abcde A! B!|dcab,dcab,ndcab,nceb,nabcde,nabcdet
A=eca A! B=- n@8 B! n@1 B=trsp B!|eca,ecan,ecan,enca,encatrsp
A=bcde A! m@6 B=trpqs n@6 B! m@7 A=cabed n@4 A!|bcde,bcdem,bcdemn,bcdemntrpqs,bcdentrmpqs,bcdentrmpqs,cabentrmpqsd
A=bea A! A=eb B=prqs B=prq A! A=abcde m@6 B=strqp B! A!|bea,eb,ebm,ebmstrqp,abmstrqpcde
A=bcad A! A=ade A=bade B%strqp A! B!|bcad,bade,badestrqp
A=bc A! A=abe A! B=pqrst n@7 B! A=edc A!|bc,abe,aben,abenpqrst,enpqrstdc
A=ad A! m@- m@- A=e A!|ad,ad,ad,e
A=bcd A! A=abde B=pqs B! A=ad A=abcde B=tq n@- B! A!|bcd,bcdpqs,bcdpqs,bcdtq,abcdtqe
A%abde A! A%ce n@3 B%rt m@- n@5 m@7 B! B~ A%cde A!|abde,abdne,abdne,abden,abdenm,abdenmrt,abdenm,cdenm
A=cd A! B=- A=edab n@4 B! A!|cd,cdn,cdn,ednab
A=bdca A! B=str m@2 A=bcd B=rpq A! B!|bdca,bdmca,bmcd,bmcdrpq
A=eac A! n@- A=c n@- A=cbea c@3 m@1 c@7 n@- A!|eac,eac,eac,eac,emac,emac,emac,mcbea
A=ecbda A! A=acd B=tqr a> A! B!|ecbda,ecbd,cd,cdtqr
A=dcae A! B=pqr/s n@0 B=_/t A=aec B! A!|dcae,ndcae,ndcaet,naetc
A%cead A! A%d A! A%bcd B=tsr n@0 B! A!|cead,d,nd,ndtsr,nbtsrcd
A=abcde A! n@- A=bcde c@3 n@4 B=pqrst B! A!|abcde,abcde,abdce,abdcne,abdcnepqrst,bdcnepqrst
A%be A! B=- n@- A%bceda m@- A! B! A%cbd A!|be,be,be,bceda,bceda,cbd
A%bde A! A%be n@3 B=prt/sq B! d@6 A%baecd B=s/tpr B! A!|bde,bden,bdenprtsq,benprtdsq,bendstpr,benastprcd
A=bce A! A=adce A! B%qprs B! m@0 A=adc B%qtps s@3 A! B!|bce,adce,adceqprs,madceqprs,madsceqpr,madscqpr,madscqtp
A=abde A! B=pst B! B=q B! n@2 A=cdba A!|abde,abdepst,abdeq,abndeq,ncdqba
A=bcda A! B=tpqsr B! n@5|bcda,bcdatpqsr,bcdatnpqsr
A=ecdab A! B=qsr/_ m@2 m@3 B=rtqp/_ B=_/rs B=r/pq A=abcd n@8 A! B!|ecdab,ecmdab,ecdmab,ecdmabn,mabncd,mabncdrpq
A=acde A! B=prts A=edba B=spq n@6 m@4 B=pqrst B! A=bce A!|acde,acden,acdemn,acdemnpqrst,bcemnpqrst
A%abe A! A%cb n@- B=pqrst B! e@1 A!|abe,abe,abepqrst,aebpqrst,cbpqrst
A=cbda A! m@- B=q/rst n@3 B=qrst/_ n@7 B! B=_/prst A=acd B! A!|cbda,cbda,cbdna,cbdan,cbdanqrst,cbdanprst,anprstcd
A=cedb A! A=beadc n@1 m@2 B=qrst B! A=abce B=qr B=_ n@8 A! B!|cedb,cnedb,cnmedb,cnmedbqrst,cmedbqrsnt,mabqrsntce,mabnce
A%bc A! A%db m@- B=qrs n@2 m@- B! A!|bc,bc,bcn,bcn,bcnqrs,dbnqrs
A%acb A! A%abcde m@1 A! A%ac B%pst m@7 B! A!|acb,amcb,ambcde,abcdem,abcdempst,acmpst
A%dbac A! n@2 n@6 A%dec c@4 B=pqst m@4 n@8 A! B!|dbac,dbnac,dbacn,dbanc,dbanmc,dbamcn,decmn,decmnpqst
A=bc A! B=qrst A=bde A=ced A=ec n@2 A=ac m@8 B! A!|bc,bcn,bcnm,bcnmqrst,acnmqrst
A=b A! A=dbce B=- A! A=ca B! A!|b,dbce,dbce,ca
A=abe A! A=bd B=- A=bac B! B~ m@- A!|abe,abe,abe,abe,bac
A=dbc A! B=p/t B! B=rst/_ B=_/prs A=ec m@3 A=cab A! A=cade A! B!|dbc,dbcpt,dbcmpt,cmptab,cmptade,cmadeprs
A=acde A! m@1 B%tqrs A=bcde B! B%pqrst r> n@- m@- A! B!|acde,amcde,amcdetqrs,amcdetqs,amcdetqs,acdetqs,bcdetqs,bcdepqst
A=acde A! B%qt A=de A! n@2 m@8 A=bcde A=db A! B!|acde,de,den,denm,dnmb,dnmbqt
A=ecda A! A=bde m@1 m@6 B=pqrs n@3 A! A=ebd A! B!|ecda,emcda,ecdam,ecdnam,bdnme,nmebd,nmebdpqrs
A=eadcb A! m@5 B%pqst A=be n@4 B! B%pqrt A=bd m@8 B! n@- A=ade A!|eadcb,eadcbm,eadcnbm,eadcnbmpqst,eadcnbpqmst,eadcnbpqmrt,eadcbpqmrt,adpqmrte
A=edbc A! B%ps n@8 B! m@- A=adce A!|edbc,edbcn,edbcnps,edbcnps,adcnpse
A%ceb A! A%bcea b@4 B=p/qrst A%abcd A! B! B=p/_ A%caed B=rst/_ A! B!|ceb,ceb,abcd,abcdpqrst,caedpqrst,caedrst
A%acd A! B=_/prst m@8 A%bcde A! A%bde B! B~ b@3 A!|acd,acdm,bcdme,bcdmeprst,bcdme,cdmbe,demb
A=c A! A=dea n@0 m@4 B=pqrs A! B!|c,nc,ncm,nmdea,nmdeapqrs
A=ae A! B=pqrst/_ m@- A=bce n@8 A! B!|ae,ae,aen,bcen,bcenpqrst
A%eab A! n@8 n@- B=qrpt B! B=psrqt B!|eab,eabn,eab,eabqrpt,eabpsrqt
A%db A! B=pqt A%adc d> m@- A%abde A! B!|db,b,b,bde,bdepqt
A=cdae A! A=ecbad B=tpr/_ A! A=eda B! A!|cdae,ecbad,ecbadtpr,edtpra
A=bed A! n@- A=ade B=q A! A=bce m@1 A! B!|bed,bed,ade,amde,mbce,mbceq
A=db A! B%pqrst n@0 n@4 A=ec B%sprt A=aecdb A! B!|db,ndb,dbn,aecdbn,aecdbnsprt
A%beca A! B=qrst B! m@8|beca,becaqrst,becaqrstm
A=ceb A! A=abcd A=cdeb m@2 A!|ceb,cemb,cdemb
A=bd A! A=dce A! n@4 B%pqst B!|bd,dce,dcen,dcenpqst
A=abd A! B=- n@7 m@5 B!|abd,abdn,abdnm,abdnm
A%becda A! B=- A%adb b> B! m@5 B=qt B! A!|becda,ecda,ecda,ecdam,ecdamqt,dbmqt
A%abcde A! A%dbea B=prs B! A!|abcde,abcdeprs,dbeaprs
A=abcde A! A=bcde a> d@7 n@2 A=bce A=ac A!|abcde,bcde,bced,bcned,cn
A=eb A! A=dabc B?pqrst B! B=pqr B=qs A! B!|eb,eb,dabc,dabcqs
A=ade A! A=cea n@4 A! m@7 B=rpsq n@1 m@6 A=eca B! A!|ade,aden,cena,cenam,cneam,cneam,cneamrpsq,necamrpsq
A=adeb A! A=ade B%qrst n@2 A! B!|adeb,adneb,adne,adneqrst
A%abcd A! A%ce B=pqrst A! m@5 B=rs B?qs A%de m@2 A%bd A! B!|abcd,ce,cem,cem,bdm,bdm
A=ce A! n@1 A=bcde n@5 n@- A!|ce,cne,cen,ce,bcde
A%abd A! B%qsrp m@- B! m@7 A%edba m@- B%pqrst A! m@1 n@7 B!|abd,abd,abdqsrp,abdqsrpm,abdqsrp,edbqsrpa,emdbqsrpa,emdbqsrnpa,emdbpqrnsat
A=ecdb A! A=eb m@5 A! A=abcd B=rp A=aecb B=prst A! A=abcde n@8 A! B!|ecdb,ecdbm,ebm,aecbm,aecbmn,abmncde,abmncdeprst
A=abd A! A=bcde m@- B%tp m@2 A! B! B%qtr m@- B!|abd,abd,abmd,bmcde,bmcdetp,bcdetp,bcdeqtr
A%bced A! n@0 A%abcde A%acde A! A%ab A! A%bde B=- B! A!|bced,nbced,nacde,nab,nab,nbde
A%abcde A! B=pq A%abc B?qrst b@7 B! A!|abcde,acdeb,acdeb,acb
A=abcde A! m@5 n@3 m@4 B%pqs A=abe B! A!|abcde,abcdem,abcndem,abcnmde,abcnmdepqs,abnmepqs
A=ebda A! A=ae A! n@3 B=pst B?qrst A=bce A! B!|ebda,ae,aen,bcen,bcen
A=abd A! B=p A=cb B! m@- B=qrp A! B!|abd,abdp,abdp,cbp,cbqrp
A=eab A! n@4 A=acde e@8 m@5 A! n@2 A=abedc A!|eab,eabn,abne,abnem,anmcde,amncde,amnbedc
A=bdec A! B%pt m@4 B! n@1|bdec,bdecm,bdecmpt,bndecmpt
A=cadb A! n@2 m@6|cadb,candb,candbm
A=cbda A! A=abde B=prst B! A!|cbda,cbdaprst,aprstbde
A=bde A! B=_/t B! m@- A=bec A!|bde,bdet,bdet,betc
A=adebc A! A=eabdc A! n@8|adebc,eabdc,eabdcn
A=dace A! A=cbe A=cade c> n@- A=dbeca B%srp n@3 B! A!|dace,dae,dae,daen,daensrp,dbensrpca
A=bd A! A=ec n@5 n@6 B=p/t B=s/_ A=adbc A! B!|bd,bdn,bdn,adnbc,adnbcs
A=abcd A! m@5 B%qts A=acde A=cabe B! A!|abcd,abcdm,abcdmqts,cmqtsabe
A%e A! m@5 A%abcde n@8 A! B=tp n@4 B! m@1 n@0 A%acde A!|e,em,emn,amnbcde,ambcnde,ambcndetp,ambcndetp,nambcdetp,namcdetp
A=abcde A! B=- B! B=- A=abce B! c> B=qrp n@4 A! n@1 B!|abcde,abcde,abcde,abde,abden,aben,anbe,anbeqrp
A%acde A! n@- A%abce A!|acde,acde,abce
A%dcae A! B=rs A%debc B?ptr A! B! A%bd B=rspq A! B!|dcae,debc,debc,bd,bdrspq
A%ade A! A%cde B%qspr n@0 A%abd m@4 A%abcde m@2 B! A!|ade,nade,nadem,namde,namdeqspr,nambcqsprde
A=abde A! n@5 m@3 A=ade B=qr/st B=s/t B! A!|abde,abden,abdmen,abdmenst,admenst
A%abc A! B=s/t B=pqs/t A%ce A! B!|abc,ce,cepqst
A=dbe A! B=srq/_ n@- A=d B! m@5 A!|dbe,dbe,dbesrq,dbesrmq,dsrmq
A=bd A! n@- n@2 B=pqt/_ B! A=db A! m@- B=- n@4 A=abc A! B!|bd,bd,bdn,bdnpqt,dnpqtb,dnpqtb,dpqtnb,pqtnabc,nabc
A=abde A! B%prt A=ade m@3 m@0 m@- A! B%rst A=cbe B! A!|abde,abdme,mabde,abde,ade,aderst,cberst
A=acde A! B%tpqrs B! m@2 A=bde A! B%tsp B!|acde,acdetpqrs,acmdetpqrs,mbdetpqrs,mbdetsp
A%bcde A! n@4 A%abced m@5 A%c A! B%_ m@8 B!|bcde,bcden,bcdenm,cnm,cnm,cnm
A=ebcd A! m@0 B%tpqr n@5 B!|ebcd,mebcd,mebcdn,mebcdntpqr
A=bc A! n@1|bc,bnc
A=bcdae A! B=qst A=d m@8 A! B!|bcdae,bcdaem,dm,dmqst
A%ab A! n@7 B=- n@4 n@3 B! m@4 n@- B?r B!|ab,abn,abn,abn,abn,abnm,abm,abm
A=acd A! B=t/sqp A=ad A! A=abcd B! n@8 A!|acd,ad,adtsqp,adtsqpn,abcdtsqpn
A%bcda A! B=qrp A%ec B=trspq n@- B! A!|bcda,bcda,bcdatrspq,ectrspq
A=bed A! A=acd e@0 B%pqst B%pqrst B! A!|bed,ebd,ebdpqrst,acdpqrst
A%abc A! n@4 n@3 B=qr/t A%dace c@7 B! A!|abc,abcn,abcn,abnc,abncqrt,dancqrte
A=aebd A! m@0 A=abcde m@4 A=bde A=db A!|aebd,maebd,aebdm,dmb
A%ace A! A%ebad A! B=p/qr n@7 A%ac A%daecb n@4 A! B!|ace,ebad,ebadn,ebadn,daecnb,daecnbpqr
A=ce A! n@6 A=abcde A! n@2 n@4 A=ba A=eadc n@8 A!|ce,cen,abcden,abncde,abcdne,abcden,enadc
A=abe A! B=rt/psq B! B=p/q n@- m@3 B!|abe,abertpsq,abertpsq,abemrtpsq,abemqp
A=ae A! n@0 B=prq n@- n@0 A=cd n@- A! n@1 B=srptq B!|ae,nae,ae,nae,ae,cd,cnd,cndsrptq
A%abde A! m@- B%rs A%abcd m@3 B! n@5 B%rtq B! A!|abde,abde,abdme,abdmers,abdmenrs,abdmenrtq,abcmdnrtq
A=bcde A! n@6 m@4 n@8 A=bd n@2 B%qpsr B! A!|bcde,bcden,bcdemn,bcdemn,bcndem,bcndemqpsr,bndmqpsr
A%abde A! B=qrst A%ead A! B!|abde,ead,eadqrst
A=bae A! n@- B%pqrst A=be A! m@0 B%sp A=bcde B%pqr A! m@4 B!|bae,bae,be,mbe,mbcde,bcdem,bcdempqr
A=badec A! A=b m@7 b@3 A=ec m@5 A! B%tprs A=bce B%prst B! A!|badec,badecm,adebcm,adebcm,ecm,ecmprst,bcmprste
A%adcbe A! n@5 A%cde A%abce A!|adcbe,adcben,abcen
A=eba A! A=bcde A=bde m@3 m@1 A!|eba,ebam,emba,mbde
A=abd A! n@2 B%pqrst A=acde A=bcae B%pqt d@0 m@3 B! A!|abd,abnd,dabn,dabmn,dabmnpqt,bmnpqtcae
A=ac A! B%pqrs n@- A=abce A=ecab A! B!|ac,ac,ecab,ecabpqrs
A%abcd A! A%ade B=rst A%abc B! B?prst n@2 m@1 A! B=qrt B!|abcd,abcdrst,abncdrst,ambncdrst,ambncrst,ambncqrt
A=dce A! A=abcde A! B=tqp A=ace B! A!|dce,abcde,abcdetqp,acetqp
A%edba A! A%adb n@5 B=trsq/_ n@3 A! B!|edba,edban,edbna,adbn,adbntrsq
A=bcd A! n@6 A=bcd B?sp m@- A! B!|bcd,bcdn,bcdn,bcdn,bcdn
A=eadc A! B%qpr n@1 B! A=cea A! A=abde A!|eadc,enadc,enadcqpr,ncqprea,nqprabde
A=aced A! A=ac A! A=debac A! B=_/rptq A=dea A=aeb A! n@- m@0 B!|aced,ac,debac,aeb,aeb,maeb,maebrptq
A=ae A! B%pqrst B! m@- m@3 B%pqrs B!|ae,aepqrst,aepqrst,aepmqrst,aepmqrs
A=ace A! B=qst m@3 B=trqp A=dcb B! A!|ace,acem,acemtrqp,dcmtrqpb
A=bde A! A=abde A! A=daec A! B%pqr B%qrst n@- B!|bde,abde,daec,daec,daecqrst
A=ac A! A=dcb A! A=bc B%stpr m@- A=aedc n@1 m@4 B! A!|ac,dcb,dcb,dncb,dncbm,dncbmstpr,aedncmstpr
A=eadb A! n@1 A=abcd B=t/s m@4 n@- A=decb A! B!|eadb,enadb,enadmb,eadmb,dmecb,dmecbts
A=edcb A! B=pqst A=ace n@5 A! B!|edcb,edcbn,acne,acnepqst
A=ae A! B=rst B! A=ebc m@- m@0 m@5 m@3 B=sprt A! B!|ae,aerst,aerst,maerst,aerstm,aermst,ermstbc,emsprtbc
A=de A! A=cadb A! n@0 A=bac A!|de,cadb,ncadb,nbac
A=abde A! n@1 B=qr/sp A=abc B! n@3 A!|abde,anbde,anbdeqrsp,abdneqrsp,abnqrspc
A%abce A! B%pqrst A%abd m@- m@0 B! A! B%rq n@2 B!|abce,abce,mabce,mabcepqrst,mabdpqrst,manbdpqrst,manbdrq
A=ac A! A=abcde c@3 A! B%prst n@- B!|ac,ac,abcde,abcde,abcdeprst
A=abde A! B=sq A=bde B! m@3 A! B=pqtrs B!|abde,abdesq,abdmesq,bdmesq,bdmepqtrs
A%abde A! A%abcde B=- A! B=tqsr B!|abde,abcde,abcdetqsr
A%bd A! n@- B=pqs/_ n@- A%abcd m@3 B! A!|bd,bd,bd,bdm,bdmpqs,abmpqscd
A%acde A! A%edbc B=tp n@6 A! B!|acde,acden,edbcn,edbcntp
A=abde A! B%qtr m@7 A=ecbd B! b> A=abde B%qrt n@2 A! B!|abde,abdem,abdemqtr,ademqtr,adnemqtr,adnemqtr,adnemqrt
A=dca A! B=pqrt m@8 B=ts m@5 m@1 A=dceba B! A!|dca,dcam,dcam,dmca,dmcats,dmcebats
A=aecb A! B=qt/ps n@- B! n@8 B?rs A=bce s@3 B! A!|aecb,aecb,aecbqtps,aecbqtpsn,aecsbqtpn,aecbn,bnce
A=acd A! n@8 m@2 B=qst n@2 B! B=st B!|acd,acdn,acmdn,acnmd,acnmdqst,acnmdst
A=bd A! B=rsqt B! B=qrst n@- A=abce A! B=tq B~|bd,bdrsqt,bdrsqt,abrsqtce,abce
A=bcde A! n@5 A=abcde m@4 m@1 B=_/ptsr m@- b@3 n@- B! A!|bcde,bcden,bcdemn,bmcden,bcden,cdebn,cdeb,cdebptsr,cdeabptsr
A=ade A! A=bcd B=qrs n@3 n@4 A! A=acde A! B!|ade,aden,aden,bcdn,acdne,acdneqrs
A=ace A! B%prt B! A=acedb B%prs n@6 B~ A!|ace,aceprt,aceprtn,acen,acendb
A=acd A! A=bcd A! A=ade B%qtrs A! B!|acd,bcd,ade,adeqtrs
A%adcb A! B=- A%abe B=rst B=rtp B! B=pts r@6 A%ac B! A!|adcb,adcbrtp,adcbtpr,adcbpts,acpts
A=acdb A! A=abcde A! B=- B! A=bae A!|acdb,abcde,abcde,bae
A=abce A! A=abce n@6 B=qrs B! n@0 n@4 B=rqp m@- n@4 n@3 B! A!|abce,abcen,abcenqrs,nabceqrs,abcenqrs,abcenqrs,abcenqrs,abcneqrs,abcnerqp,abcnerqp
A=abcde A! n@2 B=psqr/_ B!|abcde,abncde,abncdepsqr
A=baed A! B=_/qps n@1 A=bcde A=acde A! A=bd B=pqrs/t B! A!|baed,bnaed,nacde,nacdepqrst,nbdpqrst
A%bcde A! n@0 n@7 m@7 A%ad n@- A!|bcde,nbcde,bcden,bcdenm,bcdem,adm
A%ceadb A! A%acd B=prst B! A%beadc n@1 A!|ceadb,ceadbprst,cneadbprst,bneadcprst
A=bdca A! A=aced B=rst/_ B! B=_/prt m@- A! B!|bdca,bdcarst,bdcarst,arstced,acedprt
A%abcd A! A%cab B=pqrs A%ace B! B=- A! B!|abcd,abcdpqrs,acepqrs,ace
A%ce A! B=q/rtp A%abde B! B=q/r n@1 n@0 n@6 B=- B! B=prs/t A! B!|ce,ceqrtp,cneqrtp,nceqrtp,ceqrtpn,cen,abnde,abndeprst
A=ace A! n@0 A=bcde n@7 n@- A=bec a@6 A!|ace,nace,acen,ace,cea,bec
A=abdc A! m@3 B=pqt B! B=qrt B=pqrst B! A=abcd m@6 A! A=ace A!|abdc,abdmc,abdmcpqt,abdmcpqrst,abdcpqmrst,abcpqmrstd,acpqmrste
A%baed A! n@4 n@5 B=srp A%adcbe B! A! B=- A%adb B! A!|baed,baedn,baedn,baednsrp,adcbnsrpe,adcbne,adbn
A=cedba A! A=adb B=_/qtp A! B=s/t A=d n@2 A! B!|cedba,adb,adnb,dn,dnst
A%bcde A! n@- B%rptsq B%prqt B%srt B! m@8|bcde,bcde,bcdesrt,bcdesrtm
A%bce A! m@1 A%ceab B=- B=s B! B~ m@5 A! A%abcd A!|bce,bmce,bmces,bmce,bcem,ceamb,abcmd
A%dec A! B=rps/_ B?qtps A%aecd A! A%acde A! B=rt/_ n@8 B!|dec,aecd,acde,acden,acdenrt
A=eb A! B=pstr A=abe A=abce B! A=ce B?rsp B~ A! A=be A!|eb,ebpstr,eb,ce,be
A=abecd A! n@8 n@4 A=adcb B=psrt B! A!|abecd,abecdn,abecnd,abecndpsrt,andpsrtcb
A=c A! A=abc A! A=ad B=- B=qrst A! B!|c,abc,ad,adqrst
A=be A! n@3 m@8 B=prq B! n@- A=becad A!|be,ben,benm,benmprq,bemprq,bemprqcad
A=cdab A! A=abe B?qr n@3 B! A=ec m@8 A!|cdab,cdanb,cdanb,cdanbm,ecnm
A=dcb A! A=abcd A=ae A=ae A! A=cae A! A=bead B%qrst A=cabd A! B!|dcb,ae,cae,cabd,cabdqrst
A=abc A! B=srq A=edba A! m@2 m@3 B! A=ace A!|abc,edba,edmba,edbma,edbmasrq,masrqce
A=abcd A! m@5 m@- B=qrst B=prst B! B=pqt m@- B=pqtsr A=cbead B! A!|abcd,abcdm,abcd,abcdprst,abcdprst,abcdpqtsr,cbeadpqtsr
A=bcde A! B%pqt A=cda m@3 B! B%pqst A! m@3 B!|bcde,bcdme,bcdmepqt,cdmpqta,cdpmqta,cdpmqsat
A=abde A! B=pqrst m@6 m@1 m@3 m@0 B=pqs B!|abde,abdem,ambde,abdme,mabde,mabdepqs
A=cd A! B?pqrt B! A=ebd B=ptqs n@1 A! B!|cd,cd,cnd,nebd,nebdptqs
A=ce A! A=abcde m@4 A! A=acde B=_/pt A! B!|ce,cem,abcdem,acdem,acdempt
A=abce A! B=pqst n@8 n@- B!|abce,abcen,abce,abcepqst
A=beca A! A=abce n@1 m@7 A! B=pqst/_ m@2 B!|beca,bneca,bnecam,nambce,nambce,nambcepqst
A=bce A! n@8 B%pqst A=abde B! A!|bce,bcen,bcenpqst,abdenpqst
A=abc A! A=acdbe A! A=adc A! n@1|abc,acdbe,adc,andc
A%ab A! B%qt m@6 m@- B! m@6 n@-|ab,abm,ab,abqt,abqtm,abqtm
A=aeb A! n@0 B=tqs A=bda n@- B! B?prsq B! A!|aeb,naeb,aeb,aebtqs,aeb,bda
A=b A! n@1 B=st A=abcd B! m@6 m@4 A!|b,bn,bnst,bnstm,bnstm,abnstmcd
A=abe A! A=ade n@6 B%rpt m@7 n@8 m@- n@8 m@5 B! A!|abe,aben,abenm,abemn,aben,aben,abenm,abenmrpt,adenmrpt
A=ae A! n@- A=dacbe B=t/psqr B! A!|ae,ae,aetpsqr,dacbetpsqr
A%abcde A! A%aec m@8 B=_/pqrt m@1 B! A!|abcde,abcdem,ambcde,ambcdepqrt,amecpqrt
A%acde A! m@7 A%dc A%adb B=qr/st B! B=sp/r B! A!|acde,acdem,acdemqrst,acdemspr,adbmspr
A=abcde A! m@2 A=bedc B=tq m@8 n@1 A! B!|abcde,abmcde,abcdem,anbcdem,nbemdc,nbemdctq
A=ae A! B=qs B=t A=ecdb n@3 A! m@- n@6 A=aced B! A!|ae,aen,encdb,encdb,ecdbn,ecdbnt,acednt
A=beac A! A=dacb m@0 B=pqt/_ B! A=badc B=rst/_ A! B!|beac,mbeac,mbeacpqt,mbadcpqt,mbadcrst
A=bd A! m@7 B=ptrqs B! A=abc m@4 B=pqrst B~ A!|bd,bdm,bdmptrqs,bdptmrqs,bdm,abmc
A=ce A! m@1 B=pq/rst B! n@- B=pq/rt m@0 B!|ce,cme,cmepqrst,cmepqrst,mcepqrst,mcepqrt
A=bcd A! A=ba A=edbc A! n@- B=pqrst B!|bcd,edbc,edbc,edbcpqrst
A=cde A! n@6 A=dbaec n@6 n@1 A=dcb A=bce e@7 A=abcde A!|cde,cden,cden,cnde,cnde,abcnde
A=abce A! A=ad A! m@4 B=st/_ A=cde A! n@1 B=pr/st A=ade A! B!|abce,ad,adm,cdme,cndme,nadme,nadmeprst
A=ace A! A=cde B=pqrs A! B! n@7 n@5 A=abcde A!|ace,cde,cdepqrs,cdepqrsn,cdepqnrs,abcdepqnrs
A=cd A! B%pst B! B~ m@- m@3|cd,cdpst,cd,cd,cdm
A=dbcae A! A=ebda A! A=abcde d@5 n@1 A! B=qpt m@3 A=acde B! A!|dbcae,ebda,ebad,enbad,nabcde,nabmcde,nabmcdeqpt,namcdeqpt
A=bcde A! m@4 A=bceda A! n@6 m@-|bcde,bcdem,bcemda,bcemdan,bcedan
A%bad A! B=st B! m@0 n@1 n@3 B=s B!|bad,badst,mbadst,mnbadst,mbandst,mbands
A=bce A! m@0 m@-|bce,mbce,bce
A%dcbe A! m@6 n@8 m@8 B=pqrt B!|dcbe,dcbem,dcbemn,dcbenm,dcbenmpqrt
A=cd A! m@1 B=sqt A=dcae A=bde A! B!|cd,cmd,mbde,mbdesqt
A%bde A! A%cd A! m@3 A%abde B=_/ptq A%eadb A! B!|bde,cd,cdm,eamdb,eamdbptq
A=acbd A! A=bc B=- B=sqt A=bde A=b A! B!|acbd,b,bsqt
A=cdeba A! A=bc m@- n@4 A=abcde A!|cdeba,cdeba,cdebna,nabcde
A=cdbae A! B=r A=bac A=acde c@7 A! B!|cdbae,dbaec,acde,acder
A=dcabe A! B%pqst n@- m@2 A=abcde A! A=bdae m@5 A! B%st m@6 B!|dcabe,dcabe,dcmabe,mabcde,abcdem,bdaem,bdaem,bdaemst
A=abde A! m@7 B=sqrp m@7 A=bce m@8 n@0 A! B!|abde,abdem,abdem,abdem,nabdem,nbcem,nbcemsqrp
A=cdbe A! A=ce B%qp B! B%pqrst m@5 A=abcd B! A!|cdbe,cdbeqp,cdbeqmp,cdbepmqrst,abpmqrstcd
A=cdba A! B=prsq A=cd B=qrs B! B=tqs B! A!|cdba,cdbaqrs,cdbatqs,cdtqs
A%adbc A! A%acde n@0 B%pst A! B!|adbc,nadbc,nacde,nacdepst
A=ade A! A=acde A=b B?rq n@0 A! n@5 B!|ade,nade,nb,bn,bn
A=ae A! B%psrt B! B%rptsq m@- B!|ae,aepsrt,aepsrt,aerptsq
A%abce A! A%dae m@7 B=qrs n@1 A! B!|abce,abcem,anbcem,dnaem,dnaemqrs
A=cdab A! A=cea B?qrst A=acd B! c> d@0 B~ A=abce A!|cdab,cdab,dab,dab,dab,abce
A=ade A! n@1 m@0 B=- m@6 A=abcde B! A!|ade,ande,mande,andem,andem,anbcdem
A=abcde A! B%trsq n@7 n@- A=abde m@1 A! B!|abcde,abcden,abcde,ambcde,ambde,ambdetrsq
A%ace A! A%cdea n@1 B=qrs B! A! A%cadb A!|ace,ance,anceqrs,cndeqrsa,cnadqrsb
A=acde A! n@6 A=bc A! A=dbc n@- A!|acde,acden,bcn,bc,dbc
A%bc A! m@- B=sr m@2 n@- m@8 A%cde A! B!|bc,bc,bcm,bcm,bcm,cdme,cdmesr
A=cde A! A=abce A! A=bcde B=qrst n@5 m@7 B! A!|cde,abce,abcen,abcenm,abcenmqrst,bcdenmqrst
A=b A! n@7 A=ceb n@6 A!|b,bn,bn,cebn
A=abcd A! A=abcde B=sqp A! A=ac m@5 B! A!|abcd,abcde,abcdem,abcdemsqp,acmsqp
A=abde A! A=cade n@6 n@4 d> A!|abde,abden,abden,aben,caen
A=bcde A! m@0 n@5 A=ace A! B=p A=ed B! A! B=pqrst B!|bcde,mbcde,mbcden,macen,macenp,menpd,menpdqrst
A=edcba A! m@- A=ade n@2 n@2 n@- a> n@1 A!|edcba,edcba,edncba,edncba,edcba,edcb,endcb,nde
A=abcde A! B%sprt B! B~ A=ecab n@2 A!|abcde,abcdesprt,abcde,abncde,necab
A%abde A! A%cde B=ptrq B! B?p B! A!|abde,abdeptrq,abde,cde
A=d A! B=_/prt m@7 B!|d,dm,dmprt
A%edc A! m@3 A%adce B=tqs/_ m@2 B! A!|edc,edcm,edmc,edmctqs,admctqse
A=d A! B?prst A=abe A! B! B=rsq B!|d,abe,abe,abersq
A=ade A! m@4 n@2|ade,adem,adnem
A%dbea A! B=_/qrst A%abe A%ade n@- B! n@- m@3 B~ A%dbc A!|dbea,dbea,dbeaqrst,dbeaqrst,dbemaqrst,dbema,dbcm
A=cde A! A=dae B%srpt B! m@0 A! A=aebdc A=abcde A!|cde,cdesrpt,mcdesrpt,mdaesrpt,mabcdesrpt
A=bae A! m@5 m@- A=acd B=- B! m@4 B?pqrt m@4 A! B!|bae,baem,bae,bae,baem,baem,amcd,amcd
A=cd A! n@7 n@5 A=cdb A!|cd,cdn,cdn,cdnb
A=adcb A! A=abe A! m@- A=bcde B=tps b> B! m@3 A!|adcb,abe,abe,ae,aetps,aetmps,cdetmps
A=b A! B=pq/t B?p m@0 B!|b,mb,mb
A=adec A! B=pqrt A=cdbe A! A=cbe A! B!|adec,cdbe,cbe,cbepqrt
A=abde A! m@8 B=- m@3 m@2 n@7 A=adb A! B!|abde,abdem,abdme,abmde,abmden,amdnb,amdnb
A%abd A! m@5 B=trp m@8 B!|abd,abdm,abdm,abdmtrp
A=aebc A! A=bec B=p/qst B! A=adce n@8 n@8 A!|aebc,aebcpqst,aebcpqstn,aebcpqstn,adcpqstne
A%dac A! n@2 A%be A! B=_/pqs B!|dac,danc,ben,benpqs
A=abd A! n@8 A=c m@- n@3 B=_/qs n@8 B=t/qs A! n@5 B!|abd,abdn,abdn,abdn,abdn,nc,cn,cntqs
A=ecdba A! B=qsp/_ B! B=rt/_ n@6 m@3 p@2 B!|ecdba,ecdbaqsp,ecdbaqnsp,ecdmbaqnsp,ecpdmbaqns,ecdmbanrt
A=cd A! A=dbcae n@6 A=de c@4 A! B%rsqtp B!|cd,cdn,dnc,dne,dnersqtp
A=abcd A! B%srp A=bde A=ca A=a m@5 B! A!|abcd,abcdm,abcdmsrp,amsrp
A%_ A! n@8 A%ade n@4 A%bcd m@4 A!|_,n,n,nm,nmbcd
A=acde A! n@8 B%pqs n@- B!|acde,acden,acde,acdepqs
A=abcde A! B=trqsp m@7 B! n@- m@5 m@8 m@3 m@4 A=acd A!|abcde,abcdem,abcdemtrqsp,abcdemtrqsp,abcdemtrqsp,abcdetrqmsp,abcmdetrqsp,abcdmetrqsp,acdmtrqsp
A=de A! m@5 A=adc A=edc m@4 A! A=cb A! A=acdb A! n@7|de,dem,dem,emdc,mcb,macdb,macdbn
A=baced A! n@7 n@7 n@4 A=acd n@6 A=dbcea A! A=bcd m@0 n@4 B=pst B! A!|baced,bacedn,bacedn,bacend,bacedn,dnbcea,mdnbcea,mdbcnea,mdbcneapst,mbcnpstd
A%cd A! B%rsq m@4 A%bc B! B%pqr B! n@3 B%rqt B%pqrs m@- B! A!|cd,cdm,cdmrsq,cdmpqr,cdmnpqr,cdnpqr,cdnpqrs,bcnpqrs
A=bcd A! B%s A=abcde B%ptqr B! m@3 n@8 A=abce n@3 A=bda B~ A!|bcd,bcdptqr,bcdmptqr,bcdmptqrn,bcdnmptqr,bcdnm,bdnma
A=abc A! B=pqrs B! n@1 B=pqrs B!|abc,abcpqrs,anbcpqrs,anbcpqrs
A=cba A! n@- B=str A=cde B! A!|cba,cba,cbastr,cstrde
A%abdc A! n@8 n@3 A%dceab A! n@3 A%bcde m@8 A!|abdc,abdcn,abdnc,dcenab,dcenab,dcenabm,bcdnem
A=bcde A! n@1 A=abcd m@0 B=pq/rt A! A=ace n@2 A! B!|bcde,bncde,mbncde,mabncd,manbcd,mance,mancepqrt
A=beda A! n@0 B%pqrts m@5 n@5 A=bce B! B%pqrst B! A!|beda,nbeda,nbedam,bedamn,bedamnpqrts,bedamnpqrst,bcemnpqrst
A=abcde A! B=- n@- m@- m@- B!|abcde,abcde,abcde,abcde,abcde
A=abce A! m@6 A=dbac A! n@6|abce,abcem,dbacm,dbacmn
A=cad A! n@8 B=stqr A=ecd A=abc A! B!|cad,cadn,anbc,anbcstqr
A=abd A! A=bde d> m@7 A! B=pqs B=rst B!|abd,ab,abm,bme,bmerst
A=a A! A=cbd A! A=abcde B=p/qrs m@0 B! A!|a,cbd,mcbd,mcbdpqrs,mabcdpqrse
A=acde A! n@0 A=aec A=ae m@5 B%prqt m@- B! A!|acde,nacde,nacdem,nacde,nacdeprqt,naeprqt
A=bce A! B=tr A=eca A=abcde m@- B! A!|bce,bce,bcetr,abcdetr
A=abde A! A=bace A! A=bcde n@- A!|abde,bace,bace,bcde
A=adeb A! n@5 B=- n@- A=abce a@5 A! B! A=abcde B=pqst A! B!|adeb,adebn,adeb,deba,bace,bace,bacde,bacdepqst
A=bdc A! A=bde n@- A=abe B%rtq B! B%tr B! A!|bdc,bdc,bdcrtq,bdctr,abtre
A%dce A! B?rt B! m@2 n@4 m@- B=sqpt A%bcae A! B!|dce,dce,dcme,dcmen,dcen,bcane,bcanesqpt
A=abcde A! m@- m@7 B%qs B! n@5 A=abcd B~ A!|abcde,abcde,abcdem,abcdemqs,abcdenmqs,abcdenm,abcdnm
A%acbd A! m@3 A%bcd A%dbae B=qt n@8 B! A!|acbd,acbmd,acbmdn,acbmdnqt,dbamenqt
A=de A! B=pqst n@0 A=a A=ab B! A! B=pt A=abde B=- B! A!|de,nde,ndepqst,npqstab,nab,nabde
A=bcad A! A=debc A! n@4 A=cba A=acd A! n@1|bcad,debc,debcn,acnd,ancd
A=abde A! n@7 n@0 m@0 A=cbe A!|abde,abden,nabde,mnabde,mncbe
A=ace A! A=abcde A! B=trsp m@1 m@7 B!|ace,abcde,ambcde,abcdem,abcdemtrsp
A%dcabe A! n@4 B=pq n@1 B! B=pqts B~|dcabe,dcabne,dncabe,dncabepq,dncabe
A=e A! n@5 n@0 B=sprq n@- B! n@7|e,en,ne,e,esprq,esprqn
A=ceb A! B=qr n@- m@1 B!|ceb,ceb,cmeb,cmebqr
A=a A! B%sr A=caebd A=abd n@- A! B%qt B! B%qptsr m@5 n@5 n@7 B!|a,a,abd,abdqt,abdqtm,abdqtnm,abdqtmn,abdqpmntsr
A=cde A! B=pqs B! n@- A=bdae B=pqrt B! m@4 A!|cde,cdepqs,cdepqs,cdepqrt,cdepmqrt,bdaepmqrt
A%bcade A! m@- n@- A%abcde A!|bcade,bcade,bcade,abcde
A=bcd A! m@1 A=acb n@- d@2 n@- A! A=bce A=dbe B=tq B! A!|bcd,bmcd,bmcd,bmdc,bmdc,macb,macbtq,mdbtqe
A%bcd A! B=_/qrst B=p/st B! A%acd A!|bcd,bcdpst,acdpst
A%bcae A! A%ace B%pqrs B! A!|bcae,bcaepqrs,acepqrs
A=dbe A! B=sqtrp A=abde A! B! B?prtq A=bec A! B!|dbe,abde,abdesqtrp,besqtrpc,bec
A%abde A! A%abec B=sqt/p A! A%cd A! A%abcd B! A!|abde,abec,cd,cdsqtp,absqtpcd
A%dce A! A%bce n@5 m@2 A%ae B%pqtsr B%sr A! B!|dce,dcen,dcmen,aemn,aemnsr
A%bdac A! A%abcde A! B=prst B! A%eac m@7 A!|bdac,abcde,abcdeprst,abcdeprmst,eacprmst
A%bcd A! n@3 m@5 m@8 A%ab B=tsq d> B=prst A%abc A! m@0 B!|bcd,bcdn,bcdnm,bcdnm,bcnm,abnm,mabn,mabnprst
A=c A! B=q/t B! B=t/p B~ m@4|c,cqt,c,cm
A%abcd A! n@- n@- m@2 A%abde A!|abcd,abcd,abcd,abmcd,abmde
A=daec A! B=psq/_ B! B=ps/_ B! B=qs/pr B! A=abcde A! B=r/qpts B!|daec,daecpsq,daecps,daecqspr,abcqsprde,abcqpderts
A=ebd A! A=cd B?qrst B=ptsr n@4 B! B=pqrs m@7 B~ A!|ebd,ebdn,ebdnptsr,ebdnptsmr,ebdnm,cdnm
A%acde A! B=qrt A%adeb m@6 A! B!|acde,acdem,adebm,adebmqrt
A=dbce A! B=rt B! A=abe B=tpqs n@4 A=ed B! A!|dbce,dbcert,dbcenrt,dbcentpqs,entpqsd
A=abde A! B=prst B! B~|abde,abdeprst,abde
A%d A! B%rt A%bde n@7 A%cbde A! B!|d,dn,cnbde,cnbdert
A=bd A! A=abd B%pqrst B! A! A=abde A! n@2 m@5|bd,bdpqrst,abdpqrst,abdpqrste,abndpqrste,abndpmqrste
A=abcde A! B=rt A=bc B! B=qsp n@- B! A!|abcde,abcdert,abcdert,abcdeqsp,bcqsp
A=ce A! A=bcd n@4 n@- n@6 B=rsqt n@4 A! B!|ce,cen,ce,cen,cen,bcnd,bcndrsqt
A%bce A! n@6 n@- n@1 n@0 B=qr/s B!|bce,bcen,bce,bnce,nbce,nbceqrs
A=bcde A! A=edcb B=pqrst n@4 B=pqrt A! A=edab B=qsprt A! B!|bcde,bcden,endcb,endab,endabqsprt
A=abce A! B%qst A=ea B?qrst B! A!|abce,abce,ea
A=abcde A! m@- n@0 A=cbd m@1 A! n@8|abcde,abcde,nabcde,nmabcde,nmcbd,mcbdn
A=dce A! B%qrs A=dec A=de n@0 B%qrts n@5 n@7 B! A!|dce,ndce,dcen,dcen,dcenqrts,denqrts
A=bc A! B=pqrs B=pr B?qtp m@0 B! B=tsrqp A=edc B~ A!|bc,mbc,mbc,mbc,medc
A=bea A! A=bde A! m@3 A=ade B=prst A! B!|bea,bde,bdem,adem,ademprst
A=bcde A! A=abce A! m@- A=dc B=trqs A! B!|bcde,abce,abce,dc,dctrqs
A=aecb A! A=abcde B=prst/_ A! B=p/qs B=pq/_ B!|aecb,abcde,abcdepq
A=ace A! B=tsqpr n@5 B! B=pqrs A=aceb B! A!|ace,acen,acentsqpr,acenpqrs,acenpqrsb
A=abce A! B=prst/_ B! m@8 B=t/_ B!|abce,abceprst,abceprstm,abcetm
A%abde A! B%pqrs A%cbe m@0 m@2 m@0 m@0 B! A!|abde,mabde,abmde,mabde,mabde,mabdepqrs,mcbepqrs
A=bae A! m@- B=_/pqstr m@1 A=bed B! A=eba a@6 n@- B~ A!|bae,bae,bmae,bmaepqstr,bmepqsatr,bmepqsatr,bmea,meba
A=ad A! B=- A=bcd m@0 n@1 m@6 m@3 m@- B=qrtp B! A!|ad,mad,mnad,nadm,nadm,nad,nadqrtp,nbcdqrtp
A%abcde A! A%acde B=pqrs n@0 n@2 A%abcde c> m@1 n@8 m@4 A! B!|abcde,nabcde,abncde,abnde,ambnde,ambden,abdemn,abdemn,abdemnpqrs
A=bc A! B=_/rt n@2 A=bc B?trs m@- c> n@6 B=_/tqps A=abcde B! A!|bc,bcn,bcn,bn,bn,bntqps,abntqpsde
A=d A! B%prtsq A=abcde B! d@5 A=aced d@1 B?pqst B! n@7 A!|d,dprtsq,prtsqd,pdrtsq,d,dn,acedn
A%abcde A! A%cde c@7 A!|abcde,abdec,cde
A%abcd A! B=tprsq B! B=sptr m@- m@1 B!|abcd,abcdtprsq,abcdtprsq,ambcdtprsq,ambcdsptr
A=aedcb A! A=aebc a@2 d@7 n@- A!|aedcb,edacb,eacbd,eacbd,eabc
A=eda A! A=abce B=r m@3 A! B!|eda,edam,ambce,ambcer
A=ade A! m@0 A=abc A! m@4 n@0 m@3 m@- B=ps n@2 A=bde A! B!|ade,made,mabc,abcm,nabcm,nabmc,nabc,abnc,bnde,bndeps
A=ce A! m@2 A=aed A! m@8 n@6 n@- B=qr/st B!|ce,cem,aemd,aedm,aedmn,aedm,aedmqrst
A=acb A! B=pqrs A=e A! A=ebda B=rqpt A! n@3 B!|acb,e,ebda,ebdna,ebdnarqpt
A=bde A! m@5 n@- n@3 m@4|bde,bdem,bdem,bdenm,bdenm
A%bce A! A%de c> m@5 A! B=rst A%be A! B!|bce,be,bem,dm,bm,bmrst
A=beca A! m@- B=spqrt B=tqr A=cea B! n@2 A!|beca,beca,becatqr,bencatqr,nceatqr
A=abce A! B=sqp/_ m@- B!|abce,abce,abcesqp
A%bd A! B=pqrst B! m@3 B=psqrt B!|bd,bdpqrst,bdpmqrst,bdpmsqrt
A=dbca A! n@6 B%pst B%r A=be A! A=bcde A! B! n@0 A=cb B~ A!|dbca,dbcan,bne,bncde,bncder,nbcder,nbcde,ncb
A%abde A! A%de a@7 A!|abde,bdea,ed
A%bcde A! A%bde B%tpq m@8 B! A!|bcde,bcdem,bcdemtpq,bdemtpq
A=beac A! n@- B=- A=bad B! A!|beac,beac,beac,bad
A=edc A! B=- A=cbdae A=abde A! B! B=qsrt n@- A=bcd A! B!|edc,abde,abde,abde,bcd,bcdqsrt
A=bce A! m@8 A=bce A! n@5 B=st B!|bce,bcem,bcem,bcemn,bcemnst
A=abce A! B=sqt B! B=srtq n@- n@1 A=abce n@3 n@- m@6 A! B!|abce,abcesqt,abcesqt,anbcesqt,abcnesqt,abcesqt,abcesqmt,abcesqmt,abcesmrtq
A=ebcd A! m@4 m@2 A=baec A! A=eabcd A!|ebcd,ebcdm,ebmcd,bmaec,meabcd
A=bde A! B=srpq A=db n@1 n@- m@- B=prtq e@4 n@2 B! A!|bde,bnde,bde,bde,bde,bdne,bdneprtq,dnprtqb
A=aecd A! m@4 m@4 B=stp B!|aecd,aecdm,aecdm,aecdmstp
A=acde A! n@8 B=p/qt A=bea n@1 A=acd A! B!|acde,acden,ancde,ancd,ancdpqt
A%bcd A! B=prt B=qrp n@- B=tsrqp A%abd m@6 A%ced A! B!|bcd,bcd,bcdm,cedm,cedmtsrqp
A=abe A! A=bcde A=abcde B=qspr/_ A! B!|abe,abcde,abcdeqspr
A=acd A! n@- n@3 m@5 n@-|acd,acd,acdn,acdnm,acdm
A=eadc A! A=ae e@3 A!|eadc,adce,ae
A=de A! B=p/tq m@2 A=b B=_/pqrs B! A!|de,dem,dempqrs,mpqrsb
A=cde A! m@2 m@0 m@- n@- n@-|cde,cdme,mcde,cde,cde,cde
A%eacdb A! B=pqt n@5 A%bdec A! B!|eacdb,eacdbn,bdecn,bdecnpqt
A=bcde A! A=ac m@6 n@5 A! B%qrpt B!|bcde,bcdem,bcdemn,acmn,acmnqrpt
A=bcd A! A=abde A=abce A! A=bdc B%strp B%t A! B!|bcd,abce,bdc,bdct
A=edb A! B%sp m@4 m@1 B! A=abc n@2 B%pqrs A! B!|edb,edbm,emdb,emdbsp,emndbsp,mnabspc,mnabpqcrs
A=acd A! n@- A=c A!|acd,acd,c
A=bcd A! A=ace B=pqtr A! n@5 B!|bcd,ace,acen,acenpqtr
A=bedac A! m@1 m@2 A=dcba d> n@2 A!|bedac,bmedac,bemdac,bemac,benmac,nmcba
A=bcd A! A=adce B=prs A! B=qrp B! B=trpq A=cde B! A!|bcd,adce,adceqrp,adcetrpq,cdetrpq
A=eab A! n@8 B=- A=dcb A=dbaec A! B!|eab,eabn,dbnaec,dbnaec
A=abcd A! B=p/_ A=abd A! A=abe n@6 B! A!|abcd,abd,abdn,abdnp,abnpe
A=aebd A! m@- A=cdabe A! B%prst A=ace B%ptqr A=cbde B! A!|aebd,aebd,cdabe,cdabeptqr,cbdeptqr
A=acde A! B=rqst A=beadc A! m@3 B!|acde,beadc,beamdc,beamdcrqst
A=ae A! n@2 A=abde A! A=caedb d@0 A!|ae,aen,abden,daben,caendb
A=adbce A! B=rs/t A=cde B! A! A=abd B=- B! A!|adbce,adbcerst,cderst,cde,abd
A=abce A! B%pqts B%tqrs B!|abce,abcetqrs
A=bcde A! B=pqrt A=ea B?rtsq n@2 B! A!|bcde,bcnde,bcnde,nea
A=aebd A! B%qtsp n@6 B%stpq A=bd A! B! B%pqrs B!|aebd,aebdn,bdn,bdnstpq,bdnpqrs
A%dcab A! n@8 A%abde A! A%daebc b@1 A! A%abcde A!|dcab,dcabn,abden,abden,daebnc,abcdne
A=bc A! A=dce A=acde A! A=c B=srqtp B! A!|bc,acde,acdesrqtp,csrqtp
A=bcde A! A=ecabd m@2 A=abce B=prq B! A! A=abcde B=prt B! B~ e@7 A!|bcde,bcmde,bcmdeprq,abcmeprq,abcmeprt,abcme,abcme,abcmde
A%bcd A! B=- B! m@3 A%bde B=pqrst n@1 A! B!|bcd,bcd,bcdm,bncdm,bndem,bndempqrst
A=adec A! B%pqrt A=cdab A=dab A! B! m@- B%qps A=dca m@7 A! B!|adec,dab,dabpqrt,dabpqrt,dabpqrtm,dcapqrtm,dcaqpsm
A%acde A! B=sqr m@4 A%ade m@2 B! n@5 B=trqs A! B!|acde,acdem,acmde,acmdesqr,acmdensqr,admensqr,admentrqs
A%abce A! m@- B=qr/t B! A%abcd B~ n@0 A!|abce,abce,abceqrt,abce,nabce,nabcd
A%bcde A! A%ecda m@0 A!|bcde,mbcde,mecda
A=bedac A! A=acdeb B%qptr B! A=ae b@7 B%tqrp m@1 B~ A!|bedac,bedacqptr,edacqptbr,emdacqptbr,emdacb,mae
A%ab A! A%bcde m@3 m@- B=tqpsr m@- A! B=rst A%bcde B! A!|ab,abm,ab,ab,bcde,bcderst,bcderst
A%acbd A! B=s/prqt n@4 A%dcbe m@- B! c> B=qrs/t A! B!|acbd,acbdn,acbdn,acbdnsprqt,abdnsprqt,dbensprqt,dbenqrst
A=ade A! A=e B=tqp/s A=abcde n@8 n@- B! A! n@-|ade,aden,ade,adetqps,abcdetqps,abcdetqps
A=bcd A! n@- B=pqrst B! A=ade A! A=ecbd B=spqt A! B!|bcd,bcd,bcdpqrst,adpqrste,pqrstecbd,spqtecbd
A=b A! n@2 B%ps n@- m@2 A=eda A! A=ba m@7 B! A!|b,bn,b,bm,meda,edam,edamps,bamps
A=ebd A! B%pst n@3 A=bcde B! B~ n@- A=dbc m@4 A!|ebd,ebdn,ebdnpst,ebdn,ebd,ebdm,dmbc
A%bdea A! m@4 n@7 A%ec B=pt B! B=qrst A%abc B! A!|bdea,bdeam,bdeamn,bdeamnpt,bdeamnqrst,abcmnqrst
A=abde A! A=bcde m@8 B=strq B=stqp A! B!|abde,abdem,bcdem,bcdemstqp
A=ebdc A! m@5 A=abcd m@- B%pqt A! A=aedc A! A=abd B%tqsp B! A!|ebdc,ebdcm,ebdc,abcd,aedc,aedctqsp,abdtqsp
A=ab A! B%prt m@7 A=cadeb B! B%tsrq B! B%rpt A! r@6 B!|ab,abm,abmprt,abmtsrq,cadebmtsrq,cadebmrtsq,cadebmtrp
A=bde A! A=ae b@2 A! A=abd n@3 B%qrs A! B!|bde,deb,ae,aen,anbd,anbdqrs
A=dacb A! A=dea m@5 A=abd A!|dacb,dacbm,abmd
A=abde A! m@3 n@4 B%pqrst n@1 n@0 B! B%pts B!|abde,abdme,abdmne,anbdme,nabdme,nabdmepqrst,nabdmepts
A%ebad A! A%dbe m@5 A! B%qst A%abde B%srqtp B! m@- n@- A!|ebad,ebadm,dbem,dbemsrqtp,dbesrqtp,dbesrqtp,abdsrqtpe
A=abcde A! A=bcde A! B=t/qrs m@0 B! B=qtsp/r s@2 B!|abcde,bcde,mbcde,mbcdetqrs,mbscdetqr,mbcdeqtrsp
A=ed A! A=bd n@1 A! n@8|ed,end,nbd,bdn
A=abdc A! B%qrt B%rpts n@0 m@- A=bdc A! B%rs n@6 A=abce B! A!|abdc,nabdc,nabdc,nbdc,bdcn,bdcnrs,abcnrse
A=bce A! n@4 B=q/s B! A=eca A!|bce,bcen,bcenqs,enqsca
A=d A! m@5 A=acde A! B%r B%rpqs A=adc B! A! B~ m@0|d,dm,acdme,acdmerpqs,admrpqsc,admc,madc
A%bce A! n@8 A%abe A%abcd m@- B=pqrst A! B!|bce,bcen,bcen,abcnd,abcndpqrst
A=ace A! m@2 B=ptqs B!|ace,acme,acmeptqs
A%bcd A! B=pqr m@7 A%bae B=qst B! A! A%abce A!|bcd,bcdm,bcdmqst,baemqst,abcmqste
A=cade A! B?pqtr A=ab c@1 B! B=_/qrs B! A!|cade,acde,acde,acdeqrs,aqrsb
A=abcd A! A=cbd A!|abcd,cbd
A%dceb A! m@6 B?pt A%abecd n@1 B! A!|dceb,dcebm,dncebm,dncebm,anbecmd
A=acde A! n@6 A=adecb n@- c> A!|acde,acden,acde,ade,adecb
A=bce A! m@6 n@- A=edab A!|bce,bcem,bcem,emdab
A=abce A! m@5 n@-|abce,abcem,abcem
A=b A! n@1 n@- B=prs B!|b,bn,b,bprs
A=beadc A! B=pqts A=aecb B! A=cbd A! B=tqrp B!|beadc,beadcpqts,cpqtsbd,ctbdqrp
A=aebdc A! n@- A=cadb B=tpq n@- d@2 A! A=cae A! B!|aebdc,aebdc,aebdc,aedbc,cadb,cae,caetpq
A=b A! n@- n@4 B%pqt n@2 B! B%ts n@2 B%pqrs n@4 B!|b,b,bn,bn,bnpqt,bpnqt,bpqtn,bpqrns
A=abcd A! B=psqtr B! A=abe A! A=bde B=pqrt n@- B! n@1 n@6 B=qr B! A!|abcd,abcdpsqtr,abpsqtre,abpsqtre,abpqret,anbpqret,abpqrent,abqren,bqrden
A=cde A! B=pqrst A=adceb m@7 B! m@0 A!|cde,cdem,cdempqrst,mcdepqrst,madcepqrstb
A%ebda A! B=rtp B! B=pqst n@8 A%da A! B~ n@7|ebda,ebdartp,ebdartpn,dartpn,dan,dan
A%abcd A! B=s/q A%cdab c> A%aecd B! A!|abcd,abd,abdsq,aedsq
A=cdea A! A=e m@8 B=p/qs B=p/_ m@0 B=pqrs/t B! A!|cdea,cdeam,mcdea,mcdeapqrst,mepqrst
A=abc A! m@6 n@1 m@5 B%pqrt A=be B! A!|abc,abcm,anbcm,anbcm,anbcmpqrt,nbmpqrte
A=ecad A! n@2 A=ae n@- A=abc A! B=pqrs/t B=- B!|ecad,ecnad,ecad,abc,abc
A=bcde A! B%pqrs A=cdeb B! B~ A! m@-|bcde,bcdepqrs,bcde,cdeb,cdeb
A=abcde A! B%qrst B! B%ts A=adec m@6 n@6 B! A!|abcde,abcdeqrst,abcdeqmrst,abcdeqnmrst,abcdetnms,adetnmsc
A=acde A! A=dbea m@7 m@6 n@8 A=de B%rs B! A!|acde,acdem,acdem,acdemn,acdemnrs,demnrs
A=bde A! n@- m@1 A=abc n@0 A! B=pqt m@2 n@5 B!|bde,bde,bmde,nbmde,nabmc,nambc,ambcn,ambcnpqt
A=ade A! A=bde B=q/_ A=debac B?srqp A! B!|ade,debac,debac
A%ae A! B=psqr B! B=rts q> B=tsprq A%bce A! B!|ae,aepsqr,aepsr,bcpsre,bctspreq
A=eda A! A=abce A=eca A=de A! A=abcd A! A=dbca A!|eda,de,abcd,dbca
A=abde A! m@6 B=p/st A=cadbe A=dab A! B!|abde,abdem,dmab,dmabpst
A=ce A! A=acd B=rpqt/_ A=abd n@4 n@2 B! A!|ce,cen,cen,cenrpqt,nrpqtabd
A=bcde A! n@6 A=bcdae B=ps m@- B! m@7 B=t B! A!|bcde,bcden,bcden,bcdenps,bcdenpsm,bcdenmt,bcdaenmt
A=beca A! m@5 A=cd B=s/ptr b@0 A=abce A! B! B=pqr/st B!|beca,becam,becam,ambce,ambcesptr,ambcestpqr
A=dbae A! B?pqrs B%stprq B! B~ m@- A=bacde n@8 A!|dbae,dbaestprq,dbae,dbae,dbaen,bacden
A=abce A! B%tqsp A=acd B%prs B! B~ m@4 A!|abce,abceprs,abce,abcem,acmd
A=cdae A! m@3 n@- n@3|cdae,cdame,cdame,cdanme
A=acde A! B=p/qrst A=ae n@0 B=rt/s A=ceadb B=s/rpq A! B!|acde,nacde,nceadb,nceadbsrpq
A=bc A! A=acd A! A=ab m@2 A!|bc,acd,acmd,amb
A%badce A! A%eabd n@- e@3 A! n@1 n@6 B=qtr B!|badce,badce,badec,eabd,enabd,eabdn,eabdnqtr
A=abce A! n@7 n@6 A=dac B%pqtrs B! A!|abce,abcen,abcen,abcenpqtrs,dacnpqtrs
A=ce A! A=ecb B=tqrsp A! m@6 A=cde e> b@1 B! A!|ce,ecb,ecbm,cbm,cbm,cbmtqrsp,cmtqrspde
A=ae A! A=dcea A! n@- m@5|ae,dcea,dcea,dceam
A%b A! A%bcd B%sqtr A! A%aced c> A! B!|b,bcd,bd,aed,aedsqtr
A=bec A! B=pqs n@- A=dec B! A!|bec,bec,becpqs,decpqs
A=abcde A! B=ts B=psrt B! A=abcde B=sqp A=cbd A! A=cae m@1 A! B!|abcde,abcdepsrt,cbdpsrt,cmbdpsrt,cmpsrtae,cmsaeqp
A=ecdb A! m@1 A=acd B?pqrs A! n@5 B=_/st B!|ecdb,emcdb,macd,macdn,macdnst
A%ce A! A%de B%qt m@0 m@7 n@- m@5 B! A!|ce,mce,cem,cem,cem,cemqt,demqt
A%abdce A! A%bcde A! B=qsp A%ec B=prst B! A!|abdce,bcde,bcdeprst,ecprst
A%ace A! B=- n@- A%bd B! A!|ace,ace,ace,bd
A=abcd A! A=abe m@- B=pqrs A=ade B! d> A=bcd b> A!|abcd,abcd,abcdpqrs,abcpqrs,acpqrs,cpqrs
A=ed A! n@- B%pqt A=bde B! m@2 A=abde B%rqpt B%rpq n@- q@7 A! B!|ed,ed,edpqt,edmpqt,edmpqt,edmptq,abdmptqe,abdmrqpe
A=abcde A! n@- A=abce A! A=ce A! n@6 B=pqrst B! n@5|abcde,abcde,abce,ce,cen,cenpqrst,cepqrnst
A=acde A! m@1 A=bcde m@1 m@7 B=rs A! A=b B! A!|acde,amcde,amcde,acdem,bcdem,bcdemrs,bmrs
A=abe A! A=b B=prq B! B=tqps A=be B~ m@2 A=ce A!|abe,abeprq,abe,abme,mce
A=ac A! A=acde B=pst m@0 A=dbe A! B!|ac,mac,mdbe,mdbepst
A=abcd A! B=rp A=abd d> m@- B! m@- B=pqs B! A!|abcd,abc,abc,abcrp,abcrp,abcpqs,abpqs
A=abcde A! m@2 A=bde A! A=adb A! B?pqrst B!|abcde,abmcde,bmde,madb,madb
A%dcab A! m@7 B%rspt A%abcde A! n@- B!|dcab,dcabm,abcdme,abcdme,abcdmerspt
A=bcde A! B?pqrst B=srqp/_ B! m@-|bcde,bcdesrqp,bcdesrqp
A%bcd A! B=pqrs B! A%abe B?prst B! A! n@5 A%abe A!|bcd,bcdpqrs,bcd,abe,aben,aben
A=bda A! B=- A=abed B! m@0 n@- n@4 a@6 n@7 A!|bda,bda,mbda,mbda,mbdan,mbdna,mbdan,manbed
A=abcde A! A=acd m@4 A=ade B=srtq A=daeb B! B=rqs m@7 B~ A=ecdb A!|abcde,abcdme,abcdmesrtq,abcdesrmtq,abcdem,emcdb
A=dbc A! A=bac B%rs n@4 m@- A=eca A! n@7 B%stpr m@- B!|dbc,dbcn,dbcn,ecna,ecan,ecan,ecanstpr
A%abcde A! A%ebda A! B=pr B! B=qtsp A%abd B! A!|abcde,ebda,ebdapr,ebdaqtsp,abdqtsp
A%acde A! A%e A! B=- A%cb A! m@- A%dcbe B! m@8 A!|acde,e,cb,cb,cb,cbm,dcmbe
A=cdbea A! A=ce m@0 n@- A=bacd A=bcde A!|cdbea,mcdbea,mcdbea,mbcde
A=ecd A! n@2 A=_ m@6 A=ace A!|ecd,ecnd,ecndm,acnme
A=dbace A! B=qt/_ B! B=pqst/_ m@- n@- A=abcde B! a> B=pqr/s A! m@- B!|dbace,dbaceqt,dbaceqt,dbaceqt,dbacepqst,dbcepqst,bcdepqst,bcdepqst,bcdepqrs
A=cae A! m@8 A=dae e@1 A=acd A=ba m@5 A!|cae,caem,ceam,ceam,bam
A%abce A! A%dbec A%abde m@8 a> A! B=pqt/s B!|abce,abcem,bcem,bdem,bdempqts
A=aedcb A! B=prst B! A=aecd B=- d> n@2 m@3 B! m@7 A=abcd A!|aedcb,aedcbprst,aecbprst,aencbprst,aenmcbprst,aenmcb,aencbm,anbmcd
A%acde A! A%ade B=sp/r n@7 B=- B! n@5 A!|acde,acden,acden,acden,aden
A=bcde A! B=pqr/st n@6 m@- B! B=pr/st q@1 B! n@5 B=qptr/_ B!|bcde,bcden,bcden,bcdenpqrst,bqcdenprst,bcdenprst,bcdepnrst,bcdeqpntr
A=ebac A! A=abcd B%pqrst n@- A! B!|ebac,ebac,abcd,abcdpqrst
A%deb A! A%abc B=qr A! m@5 B=rs n@2 B!|deb,abc,abcm,abncm,abncmrs
A=cabde A! n@4 B=_/rt n@0 A=bdca n@- A! B!|cabde,cabdne,ncabde,cabde,bdca,bdcart
A=cde A! B%pqr m@- m@2 B!|cde,cde,cdme,cdmepqr
A%abce A! B=pqrst B!|abce,abcepqrst
A=edc A! m@- A=de A=acdb A!|edc,edc,acdb
A=abdc A! m@7 B=pqrt B! B~ n@3 A=edb A=becd A!|abdc,abdcm,abdcmpqrt,abdcm,abdncm,bnecmd
A=bcde A! B=pqs m@- m@0 B=- B!|bcde,bcde,mbcde,mbcde
A=cbe A! A=cbde c> B%pqrs B! B%ts p@4 A=da A=abce B! A!|cbe,be,bepqrs,beqrps,best,abcest
A=ac A! B=qs/t n@7 B! A=bed n@2 B?pqt A! n@5 B!|ac,acn,acnqst,acnqst,nqstbed,qstbend,bend
A=bcda A! A=cbd n@6 A! n@7 B=pqr/st n@4 m@2 B! A=abed A!|bcda,bcdan,cbdn,cbdn,cbdn,cbmdn,cbmdnpqrst,abmednpqrst
A=cde A! B=ptqs m@5 A=badce B! A! n@1 A=ad n@8 A!|cde,cdem,cdemptqs,badcemptqs,bnadcemptqs,badcemptnqs,admptnqs
A%abdce A! A%bad n@2 B=rs/_ B! A!|abdce,abndce,abndcers,bandrs
A=dceb A! A=bcd m@8 d@6 B=qrt B=rtsqp A! B!|dceb,dcebm,cebmd,bmcd,bmcdrtsqp
A=ae A! m@6 B=_/t n@7 m@- B! n@- n@0 m@4 B=qr/tp B!|ae,aem,aemn,aen,aent,aet,naet,naetm,naetmqrp
A%cabd A! m@- m@- A%bdc A!|cabd,cabd,cabd,bdc
A%bad A! A%cbae A! n@- B=pqr/s B=st/_ A%abcde A! B!|bad,cbae,cbae,abcde,abcdest
A=cbd A! A=bcde n@- B=st A=acde m@- A! B!|cbd,cbd,cbd,acde,acdest
A=abcde A! B=pqrs/t B! m@1 n@2 B=p/qrs B?rqs A=abce B=rtq/_ A! B!|abcde,abcdepqrst,ambcdepqrst,amnbcdepqrst,amnbcepqrst,amnbcertq
A%abcd A! n@4 B=p/_ B! B=_/qsr A%bced B=pqs/t A! B!|abcd,abcdn,abcdnp,bcednp,bcednpqst
A=bdce A! m@6 n@- A=ced A!|bdce,bdcem,bdcem,cemd
A=dbae A! A=adbec B%ptr B! m@7 B%rst B! m@5 A!|dbae,dbaeptr,dbaeptrm,dbaerstm,dbaermst,adbermstc
A=ecda A! A=bde B=pqrt A=abc B! A!|ecda,ecdapqrt,apqrtbc
A=abce A! n@2 B=p B! n@1|abce,abnce,abncep,anbcep
A=ae A! B%qst A=ac B! A! n@2 A=bacde B%str n@8 m@- B! A!|ae,aeqst,aqstc,aqnstc,aqstcn,aqstcn,astrcn,bastrcnde
A%abcd A! A%ade c@4 B=pstr/_ B=- n@2 A%dce B! B~ A!|abcd,abdc,abndc,abndc,abndc,dcne
A=a A! A=abcd a> m@2 n@1 A!|a,_,m,mn,mnbcd
A=bcde A! m@8 B=_/pq B! B=- B!|bcde,bcdem,bcdempq,bcdem
A%abcd A! B=qp m@6 A%ade m@- A! A%bcd A! A%abde B! A!|abcd,abcdm,abcd,ade,bcd,bcdqp,abdqpe
A=ec A! A=dc B%prst m@8 B%qr n@7 A! B!|ec,ecm,ecmn,dcmn,dcmnqr
A=edb A! A=abcde d@4 m@5 A!|edb,ebd,ebdm,abmcde
A%bcd A! A%bac B%qspt A! m@0 A%abc b> B! A!|bcd,bac,mbac,mac,macqspt,mbcqspt
A=dceab A! A=abcde B=pqr A=bea n@- B! e> A!|dceab,dceab,dceabpqr,dcabpqr,bpqrea
A=deca A! A=ace A! m@3 n@3|deca,ace,acem,acenm
A%cdbe A! n@5 A%abcde B=pqs n@1 n@1 B! m@4 m@5 B=qs B! A!|cdbe,cdben,cndbe,cndbe,cndbepqs,cndbmepqs,cndbempqs,cndbemqs,anbcdmqse
A%ceda A! m@0 B%spqr A%cad n@5 m@4 m@6 A! B!|ceda,mceda,mcedan,cedamn,cedanm,cadnm,cadnmspqr
A%ace A! A%bcde A! B=tprqs n@- B=prs A%abcde A! A%bc A! n@7 B!|ace,bcde,bcde,abcde,bc,bcn,bcnprs
A=ade A! B=qrst A=beac m@5 A=acdb a> B! A!|ade,adem,dem,demqrst,cdmqrstb
A=ab A! A=bcde m@- B=pqst A=dbce B=qt A=abde A! B!|ab,ab,abde,abdeqt
A=ed A! A=acde m@8 A=bce B=pr/sq A=adce A! A=abce A! B!|ed,edm,admce,ambce,ambceprsq
A=dec A! A=abcd A! B=p/rt B=_/pqrs n@- B! A=adebc B?qrt A=edb A! B!|dec,abcd,abcd,abcdpqrs,edpqrsb,edb
A%bcea A! B=srtpq B! A%bdca B=prs A! B=pqrt B! A%cb A!|bcea,bceasrtpq,bdcasrtpq,bdcapqrt,cbpqrt
A=bcde A! B=_/pqr A=ace m@0 n@8 B=rs/_ n@4 B! A!|bcde,mbcde,mbcden,mbcdne,mbcdners,macners
A=aecb A! B=pqrt B=pqrst A=bcd B! B~ A! m@2 n@8|aecb,aecbpqrst,aecb,bcd,bcmd,bcmdn
A=abcd A! B?pqrst B=- B! B~|abcd,abcd,abcd
A=dbe A! A=bcd n@7 B=pq d@7 A! B!|dbe,dben,bend,bncd,bncdpq
A=dac A! B%pqt A=bcde B! n@2 A=ce B%pr B! A!|dac,dacpqt,dancpqt,dancpr,ncpre
A=abcde A! A=abd B=qst A! A=bce m@1 B! B=q B! A!|abcde,abd,ambd,ambdqst,ambdq,mbqce
A=dac A! n@4 A=abcde d@4 B=rpq A! B! n@3 n@-|dac,dacn,acnd,abcnde,abcnderpq,abcnderpq,abcderpq
A=ea A! n@4 A=ceda A!|ea,ean,cedan
A%dbeac A! m@5 A%cde A!|dbeac,dbeacm,cdem
A%be A! A%ad A! n@- m@2 B?pq B=qrst A%abd A! A%da A! B!|be,ad,ad,adm,abmd,dam,damqrst
A=abc A! n@- m@5 B=qst A=abcde m@0 B! b@7 A!|abc,abc,abcm,mabc,mabcqst,macqstb,macqstbde
A=eadc A! A=ace n@6 B=_/s A! m@- m@- B!|eadc,eadcn,acne,acne,acne,acnes
A%abcde A! B%pqrst m@- A%abce n@- B! n@- m@8 B%qrpst m@7 B! A!|abcde,abcde,abcde,abcdepqrst,abcdepqrst,abcdepqrmst,abcdepqmrst,abcdeqrmpst,abceqrmpst
A=abd A! A=abcd B%tqs A=bad B! A!|abd,abdtqs,badtqs
A=abcde A! B=qstr B=sqp B=rpst A=da A=dceab B=pqt B! A!|abcde,abcdepqt,dcepqtab
A=da A! A=be B=_/sq B! A=ace A! A=cde B?stqrp A! B!|da,dasq,asqce,sqcde,cde
A=b A! m@- A=abcde n@3 B=pst n@- n@6 m@6 B! A!|b,b,bn,b,bn,bnm,bnmpst,abnmpstcde
A=abcde A! m@5 B=pqrst A=c A! B!|abcde,abcdem,cm,cmpqrst
A%abc A! A%bde B=prst B! A!|abc,abcprst,bdeprst
A=cebad A! n@7 m@8|cebad,cebadn,cebadnm
A=dbca A! B%pqst A=dea A! B!|dbca,dea,deapqst
A=cde A! A=bde B=pqr m@- m@6 B! A!|cde,cde,cdem,cdempqr,bdempqr
A=be A! B=pqrs m@1 B=- A=ca A! B!|be,bme,mca,mca
A=abce A! B%pqt m@4 B! B%tqsp m@8 q> t> B!|abce,abcem,abcempqt,abcepqtm,abceptm,abcepm,abcetmp
A=bce A! A=bcde m@8 A! m@4 A=abde n@6 A! B=pqtr B!|bce,bcem,bcdem,bcdem,bcdemn,abdemn,abdemnpqtr
A=abce A! A=edba B=srtp m@- B=rstpq A! m@4 B! m@3 A=bce A!|abce,abce,edba,edbam,edbamrstpq,edbmarstpq,bmrstpqce
A=d A! m@8 B=- B=_/stprq A=eda A! m@7 A=a m@7 B! A!|d,dm,edma,edam,edam,edamstprq,amstprq
A=bcd A! B?pst n@7 B%sqr B!|bcd,bcdn,bcdnsqr
A%bced A! n@- m@- B=pqsr n@- B! m@4 A%cedba B=s n@1 B! A!|bced,bced,bced,bced,bcedpqsr,bcedmpqsr,bncedmpqsr,bncedms,cnedbmsa
A=dcabe A! A=cb B=pqrs B! A! B=pr B=rst n@6 B?rt B~|dcabe,dcabepqrs,cbpqrs,cbpqrsn,cbn
A=abe A! m@0 B%tsqr n@5 B!|abe,mabe,maben,mabentsqr
A=ad A! A=abd n@4 B=pqrt B! A!|ad,adn,adnpqrt,abdnpqrt
A=bed A! m@2 m@5 A=eabd m@2 A=abcd A! m@5 B=rpt B!|bed,bemd,bedm,bemd,abmcd,abcdm,abcdmrpt
A=abcd A! m@0 n@1 B%ps B! m@1 n@- A=edcb A!|abcd,mabcd,mnabcd,mnabcdps,nmabcdps,mabcdps,medpscb
A=acb A! m@1 A=ac A! A=ecab B?rqs B! A! B=pqr/st B!|acb,amcb,amc,amc,mecab,mecabpqrst
A=bcde A! A=bdcea B%pqs A! A=c n@7 A! B!|bcde,bdcea,bdcean,cn,cnpqs
A=eca A! B%qr A=abe B! B%p m@0 m@4 B! A!|eca,ecaqr,mecaqr,ecaqmr,ecapm,apmbe
A=bed A! A=eabd m@0 B=_/qrs A! B! m@3 n@1 B=r/pt B!|bed,mbed,meabd,meabdqrs,eabmdqrs,enabmdqrs,enabmdrpt
A=dcea A! n@6 B=pqrst B!|dcea,dcean,dceanpqrst
A%ea A! m@2 m@8 n@- B=prs/_ A%abcde B! A!|ea,eam,eam,eam,eamprs,abmprscde
A=cd A! n@5 n@2 n@4 m@3 m@5|cd,cdn,cdn,cdn,cdnm,cdnm
A%cdab A! A%ac n@8 n@5 B=q/_ B! A!|cdab,cdabn,cdabn,cdabnq,acnq
A=abd A! A=abdc B=qp/_ n@- A! A=cbda B! n@- n@0 A!|abd,abd,abdc,abdcqp,abdcqp,nabdcqp,ncqpbda
A=abcde A! A=bad A! B=_/prt A=ebdc n@- A! B! A=be B=_/pqst A=ecd n@2 A! B!|abcde,bad,bad,ebdc,ebdcprt,ebndcprt,encprtd,encpqstd
A=dce A! B=tsp B! B=pqrt B~ m@4 m@-|dce,dcetsp,dce,dcem,dce
A=ae A! n@- B=qst n@5 n@1 B=- A=acde m@4 B! A!|ae,ae,aen,ane,anem,anem,ancdem
A%a A! A%abcd B=rst B?tpsq A! m@5 B! m@2|a,abcd,abcdm,abcdm,abmcd
A=ad A! m@1 n@6 n@2 A=ce n@6 A!|ad,amd,amdn,amnd,amdn,mnce
A=cdba A! B=pqst B! B=rst m@- m@7 A=de m@- A! B!|cdba,cdbapqst,cdbapqst,cdbapqsmt,cdbapqst,dpqste,drste
A=ae A! B=rt n@2 A=c A=bca B! n@6 B=rspq A! B!|ae,aen,aenrt,aertn,bcartn,bcarnspq
A=ac A! B=t/r n@- B!|ac,ac,actr
A=ce A! B=pqrs A=cd B! A!|ce,cepqrs,cpqrsd
A=de A! A=bcde n@3 A!|de,den,bcden
A=cad A! A=c m@- m@- A=bcde A!|cad,cad,cad,bcde
A=adc A! n@0 A=c A! B=r m@- n@- m@2 B! m@2|adc,nadc,nc,nc,c,cm,cmr,crm
A=abcde A! B=- B! m@0 A=dba A=abc A!|abcde,abcde,mabcde,mabc
A=ae A! n@4 A=dabe A!|ae,aen,daben
A%edac A! A%bcde B%qrt A%e A%cb B! B%prqs B~ A!|edac,edacqrt,edac,cb
A%abce A! A%eadc m@5 A%dc B%ptr m@3 B%pqrt n@7 A! m@5 B!|abce,abcem,abcme,abcmen,dcmn,dcnm,dcnmpqrt
A%abce A! n@3 A%acde B=rtpq A%bcde A%ace B! B=tsp B=sptqr B! A!|abce,abcne,abcnertpq,abcnesptqr,acensptqr
A=bed A! A=a m@7 B=prs m@- B! B=pqt r@0 n@8 B! A!|bed,bedm,bed,bedprs,rbedps,rbedpsn,bedpnqt,pnqta
A=abc A! A=cd m@4 B=pts A! A=ade A! n@- A=bcde B! A!|abc,abcm,cmd,made,made,madepts,mbcdepts
A%ad A! m@- B=pqrst A%ce m@3 A%baec n@6 B! n@2 A!|ad,ad,adm,admn,admnpqrst,adnmpqrst,banmpqrstec
A=bed A! B=qtp B! A=deb B=pqrst q@6 B! e> A!|bed,bedqtp,bedtpq,bedpqrst,bdpqrst,dpqrsteb
A=c A! A=abde B%ptrs A! m@2 B! A=acde A! m@3 A=ad A!|c,abde,abmde,abmdeptrs,amcdeptrs,acdmeptrs,admptrs
A=abcde A! n@- A=bcde n@4 A!|abcde,abcde,abcdne,bcdne
A=bcde A! m@- B%pqs n@5 m@2 A=adbec n@6 B! A!|bcde,bcde,bcden,bcmden,bcmden,bcmdenpqs,madbenpqsc
A=bcde A! m@3 m@8 n@8 B=- B!|bcde,bcdme,bcdem,bcdemn,bcdemn
A%abde A! A%cea A%be A! m@6 B=rt n@8 A%ebad A%abcde m@6 A! B!|abde,be,bem,bemn,benm,abnmcde,abnmcdert
A%cbda A! n@- n@5 A%eca B=- A%abde A%da m@- n@0 B! B~ m@- A!|cbda,cbda,cbdan,cbdan,ncbda,ncbda,ncbda,ncbda,nda
A%abcd A! n@7 A%adc m@3 A! m@- A%bc A! A%bc B=q/rt A! B!|abcd,abcdn,abcmdn,adcmn,adcn,bcn,bcn,bcnqrt
A=abcde A! n@8 A=abcd n@5 b> m@3 B=pqs m@- B=pqrst m@5 A! B!|abcde,abcden,abcden,acden,acdmen,acden,acdenm,acdnm,acdnmpqrst
A%eba A! B=qr/s n@7 n@- A%eba A! B!|eba,eban,eba,eba,ebaqrs
A%acd A! B=qr B! B~ n@0 n@3 m@8 A%abc n@0 m@5 A!|acd,acdqr,acd,nacd,acdn,acdnm,nacdm,nacdm,nabcm
A=acde A! n@0 n@- n@6 B=p/q B!|acde,nacde,acde,acden,acdenpq
A=abce A! A=eabc n@0 m@8 n@- B=qsr A! B!|abce,nabce,nabcem,abcem,emabc,emabcqsr
A=ebcd A! B%str A=bc m@1 n@5 A! B!|ebcd,embcd,embcdn,mbcn,mbcnstr
A%abcde A! n@1 B%rts A%bcde B%prq a@1 n@- B! A!|abcde,anbcde,nabcde,abcde,abcdeprq,bcdeprq
A=ba A! m@8 n@6 B=ts B! B=pqs A=dacb A! B!|ba,bam,bamn,bamnts,damntscb,damnpqscb
A=cde A! B=pqrst B! B=stp m@8 A=_ A! A=bcde A! B!|cde,cdepqrst,cdepqrstm,pqrstm,pqrstmbcde,stmbcdep
A=a A! B=pst A=abcd m@6 A=ab A! B!|a,am,amb,ambpst
A=dac A! A=bcde n@7 B=pq/rst B! B~ m@7 A!|dac,dacn,dacnpqrst,dacn,dacnm,bcnmde
A=dcbe A! B=- n@- B!|dcbe,dcbe,dcbe
A=abcde A! B=tp n@2 A=bcde A! B! B=ptrq B!|abcde,abncde,bncde,bncdetp,bncdeptrq
A%dacb A! m@8 A%abcde B=tsr/_ B=pq/rt A! n@3 A%bcde A! B=p/r B!|dacb,dacbm,abcdme,abcndme,bcdnem,bcdnempr
A%beacd A! m@7 B=trspq B! A%abce m@- c@0 A! B=pst A%abcd B! A!|beacd,beacdm,beacdmtrspq,beacdtrspq,cbeadtrspq,eabctrspq,eabcpst,dabcpst
A%dbaec A! A%acde A%ace n@5 A!|dbaec,dbaecn,acen
A=bce A! n@5 n@5 A=ecbda B=srpt/_ B=qr/_ A! B!|bce,bcen,bcen,encbda,encbdaqr
A=bac A! A=cdae m@7 m@- A! A=dca n@- A! B=prst/_ B!|bac,bacm,bac,cdae,cdae,dca,dcaprst
A=abce A! A=abce n@2 B%pqs B%qrs A! A=acde A! m@6 B!|abce,abnce,abnce,ancde,ancdem,ancdemqrs
A%eb A! B=prs B! B?stp m@1 p@2 B=pqrst A%dbc B=pt A! B!|eb,ebprs,embprs,empbrs,dmpbrsc,dmpbct
A=dca A! n@6 B=rt/q A=abcde B=pq/s B=q/st A=abcde B! A!|dca,dcan,dcanqst,anqstbcde
A=abde A! A=abcd A=abe n@1 A!|abde,anbde,anbe
A%abe A! B=ps/t B! A%aedc a@8 B=rpq/_ A! A%acdb m@- m@7 A! n@3 B!|abe,abepst,bepsta,edpstac,edpstac,edpstacm,cdpstabm,cdpnstabm,cdrpnabmq
A=abd A! m@- m@7 n@-|abd,abd,abdm,abdm
A=dbe A! A=bc B%prst b@6 B! B%pqr A! B!|dbe,deb,debprst,bprstc,bpqrc
A=abce A! A=cde n@- A! n@4 B=rq n@2 A=daebc A! B?prst A=bcde A! B!|abce,abce,cde,cden,cdne,dnaebc,nbcde,nbcde
A=ce A! B=pqrst/_ A=bac B! A!|ce,cepqrst,bacpqrst
A%dea A! A%ace B=prs A! B! A%abde A! A%dec B=- A! B! B=pqt B!|dea,ace,aceprs,abdprse,decprs,dec,decpqt
A=abde A! m@1 B%qrst B!|abde,ambde,ambdeqrst
A=acde A! m@- B=prt A=abde A=ab A! B!|acde,acde,ab,abprt
A%aecbd A! m@3 A%bcde A! B=rs/t m@- n@- B!|aecbd,aecmbd,bcdme,bcde,bcde,bcderst
A=abcd A! B=prst B! A=edc B=str B=pqrst B=- n@- A! A=adce A! B!|abcd,abcdprst,abcdprst,edprstc,adprstce,adce
A%abcd A! A%ab m@- n@3 A! n@4 B=_ B=pts n@- A%edac A! B!|abcd,abcd,abcnd,abn,abn,ab,edac,edacpts
A=ad A! m@6 B%sp A=bde B! A=ace m@8 A=ace B%pr A! B!|ad,adm,admsp,adspm,aspmce,aprmce
A=be A! m@6 B?rsp m@0 A=ecba B! A!|be,bem,mbe,mbe,mecba
A%adb A! m@8 m@7 n@- B=s/q m@0 A%abcde A%ace A! B!|adb,adbm,adbm,adbm,madb,mace,macesq
A=bcde A! A=cde A=cb c> e@6 B?pqrt n@0 A! B!|bcde,bde,bde,nbde,nb,nb
A=daec A! B=p/qrst n@6 B! m@6 A=abc B=s/_ B! A!|daec,daecn,daecnpqrst,daecnpmqrst,daecnms,abcnms
A=adbce A! A=dbc A! A=cde A!|adbce,dbc,cde
A=cde A! B=pqst B!|cde,cdepqst
A=dabec A! B=pr B! B=pqt A=acde B! n@- B~ m@- A!|dabec,dabecpr,dabecpqt,dabecpqt,dabec,dabec,acde
A=cba A! m@7 A=bce n@- n@4 A!|cba,cbam,cbam,cbamn,bmnce
A=abc A! A=edca m@4 n@0 n@7 A!|abc,abcm,nabcm,abcmn,edcmna
A=dac A! A=b A! A=abce B%pqrs m@- B! A!|dac,b,b,bpqrs,abpqrsce
A=cead A! A=bca A! m@1 B=p/qst B=_/rtqp B!|cead,bca,bmca,bmcartqp
A%ae A! A%abcd A! m@- m@4 m@- m@7 A%aecdb m@6 A!|ae,abcd,abcd,abcdm,abcd,abcdm,abcdm,aecdmb
A=bea A! A=edab n@- a@8 A! B%pr B!|bea,bea,bea,edab,edabpr
A=bcde A! m@4 m@0 n@4 n@3|bcde,bcdem,mbcde,mbcdne,mbcnde
A=bea A! B%pqst n@6 m@4 B!|bea,bean,beanm,beanmpqst
A%edca A! A%dea B%trp A! A%ace A! B!|edca,dea,ace,acetrp
A%becd A! B%sprqt B! B~ A%ce A!|becd,becdsprqt,becd,ce
A=acde A! m@- n@0 m@1 A=abc B=tpqsr B?qrst B! B=qrst A! B!|acde,acde,nacde,nmacde,nmacde,nmabc,nmabcqrst
A=acd A! A=cd B=pqs B! A! B?p A=cae n@1 A! B!|acd,acdpqs,cdpqs,cndpqs,cnpqsae,cnae
A=dbeca A! m@8 m@8 n@7 B?rqp B!|dbeca,dbecam,dbecam,dbecamn,dbecamn
A=abcde A! B=pqt B! m@3 B=pqt m@6 A=bde B=stq n@6 A! B! m@-|abcde,abcdepqt,abcmdepqt,abcdepmqt,abcdepnmqt,bdepnmqt,bdenmstq,bdenstq
A=ceb A! B=tprq m@4 A=abce A! B!|ceb,cebm,abmce,abmcetprq
A=bde A! B%rtpsq B! A=abcde A! A=acde n@7 A!|bde,bdertpsq,abcdertpsq,abcdertnpsq,acdertnpsq
A=ac A! n@3 m@3 B%pqrs A=abce B%rqts B! A!|ac,acn,acnm,acnmrqts,abcnmrqtse
A=ba A! A=acb B=srt n@5 A=eab A=dac B! a> B=prt A=a B! A!|ba,ban,bansrt,bnsrt,bnprt,nprt
A=deab A! n@- A=bc A=baec B=t/psq m@7 n@8 n@- A=edb m@1 A! B!|deab,deab,deabm,deabmn,deabm,dmeab,medb,medbtpsq
A%ade A! n@- B%qrp n@5 n@0 A%abcde A! B!|ade,ade,aden,nade,nabcde,nabcdeqrp
A=acde A! m@6 A=abd B%rs m@7 A! B%pst B%sp B!|acde,acdem,acdem,abdm,abdmsp
A%bc A! B=pqrst n@- A%ce m@- A! A%abce n@7 m@1 A%bcde B! A!|bc,bc,bc,ce,cen,cmen,cmenpqrst,bmcnpqrstde
A=abcd A! B=prq B=pqts B! m@5 B~ n@1 A=deca n@1 n@2 A!|abcd,abcdpqts,abcdpmqts,abcdm,anbcdm,anbcdm,abncdm,ndmeca
A=cd A! B=s/_ B=_/qts n@7 m@6 A=abd B! A!|cd,cdn,cdnm,cdnmqts,abdnmqts
A%adc A! A%bead B?rtqs A%cb A! B!|adc,cb,cb
A=dbec A! A=bced B=tspqr B! c@4 m@5 B=pqrt s@2 B! m@5 A!|dbec,dbectspqr,dbetcspqr,dbetcmspqr,dbsetcmpqr,dbecmpqrt,dbecpmqrt,bcpmqrted
A%bce A! A%de c> B=srpqt n@- A! B!|bce,be,be,d,dsrpqt
A=cab A! B%pqrt B%trqsp B%t A=abcde m@- A! m@5 A=deb n@7 B! A!|cab,cab,abcde,abcdem,abcdemn,abcdemnt,demntb
A=bcd A! B=- m@6 B! n@6 A=abd n@- A! B=pqrst B!|bcd,bcdm,bcdm,bcdmn,bcdm,abdm,abdmpqrst
A=ce A! n@-|ce,ce
A=bcde A! A=ac A! B=- m@8 B=ptsq B=rst B!|bcde,ac,acm,acmrst
A%bcae A! B%rt A%bc A! A%ade B?pqs m@6 A%dabe A! B!|bcae,bc,bcm,dambe,dambe
A%dceb A! A%abd B=qst A! m@- m@0 B!|dceb,abd,abd,mabd,mabdqst
A%bde A! m@- A%ace n@1 n@3 B=qrst B! A%dbeca e> A! A%abc A!|bde,bde,bnde,bden,bdenqrst,bdnqrst,dbnqrstca,abnqrst
A=be A! A=dce n@3 A! A=dab A! A=e A=bcd A!|be,ben,dcen,dnab,nbcd
A%be A! B=- n@6 B=- B!|be,ben,ben
A=ade A! B=- B=pqt A=dea A=bd B! A=cdae B=qs A! B!|ade,adepqt,cdaepqt,cdaeqs
A=dbc A! B%str B! A=ea A! B%pqrst A=adeb n@3 B! A!|dbc,dbcstr,strea,strnea,pqrneast,pqrnastdeb
A=abd A! n@1 B?spq B?strq A=cd B%prst A! A=bae B%ps A! B!|abd,anbd,ncd,nbae,nbaeps
A=abcd A! B=_/qrst A=abce A! A=ec B?qr m@2 m@- n@- A! B!|abcd,abce,abmce,abce,abce,ec,ec
A=cade A! A=abcd B=pqrs A=abcde B! A!|cade,cadepqrs,abcdepqrs
A%acb A! n@4 B=rps m@- B=pqrs B!|acb,acbn,acbn,acbnpqrs
A%cdae A! n@4 B=_/srt m@- B! B=- B!|cdae,cdaen,cdaen,cdaensrt,cdaen
A%acde A! B=qtsp B! m@- A%be A! m@7 B=pqrt A%bcde A! B!|acde,acdeqtsp,acdeqtsp,beqtsp,beqtspm,bcqtspmde,bcpmdeqrt
A=cbed A! B=pqts m@8 A=abc A! m@8 m@6 A=cab B! A!|cbed,cbedm,abmc,abcm,abcm,abcmpqts,cmpqtsab
A%be A! n@0 n@-|be,nbe,be
A=becda A! m@3 A=abcde m@5 m@- B=pqt m@- m@6 A! B!|becda,becmda,becdam,becda,becda,becdam,ambcde,ambcdepqt
A=bce A! B%rt A=da B%qs B! c@0 A!|bce,bceqs,cbeqs,qsda
A=bcde A! n@0 n@6 A=abcde B=rqp m@- n@2 n@4 B! A!|bcde,nbcde,bcden,bcden,bcnde,bcden,bcdenrqp,abcdenrqp
A=abce A! B=pqrst n@- m@7 m@- A=abe B! n@- A!|abce,abce,abcem,abce,abcepqrst,abcepqrst,abepqrst
A=dbce A! m@- m@1 n@1|dbce,dbce,dmbce,dnmbce
A=bce A! n@2 B=qrst B!|bce,bcne,bcneqrst
A=dae A! n@0 A=bdaec n@- B=_/pqrt n@2 A=abce m@8 B=- B! A!|dae,ndae,dae,dane,danem,danem,anbcem
A=bce A! B?qt m@- B! B~ n@1 A=ed A!|bce,bce,bce,bce,bnce,ned
A=abce A! n@4 n@1 B=- B! B=qrs A=cdbae A! B! A=bcea A!|abce,abcen,anbce,anbce,ncdbae,ncdbaeqrs,nbceqrsa
A%eda A! A%bcde B=ptrs n@7 m@8 A! B!|eda,edan,edanm,bcdnme,bcdnmeptrs
A=bd A! m@7 n@1 n@8|bd,bdm,bndm,bdmn
A=acdbe A! n@4 B=- m@1 B! A=dba a> B=qst c@7 m@7 B! m@8 A!|acdbe,acdbne,amcdbne,amcdbne,mcdbne,mdbnec,dbnecm,dbnecmqst,dbnecqstm,dbnqstma
A=decab A! n@- m@- m@5 A=dca m@6 B=- A! m@- A=abcde A! B!|decab,decab,decab,decabm,decabm,dcam,dca,abcde,abcde
A=abcde A! B=qtp A=cad B! A! A=abcde n@7 A!|abcde,abcdeqtp,cadqtp,cadqtpn,abcdqtpne
A=bdcea A! m@2 n@2 n@2|bdcea,bdmcea,bdnmcea,bdnmcea
A%acbde A! B=qrst n@5 A%abcde A! A%ce A! B?tsq B!|acbde,acbden,abcden,cen,cen
A%cd A! B=st B! B=tpsqr B=st A%abcde B=prt B! A!|cd,cdst,cdprt,abprtcde
A=ce A! B=pr n@0 A=abce B=tqrs B=qs A! B!|ce,nce,nabce,nabceqs
A=caedb A! m@2 m@- A=c A!|caedb,camedb,caedb,c
A=abcde A! A=de e@6 B=spr A! m@8 n@- A=abcd n@- B! A!|abcde,abcde,de,dem,dem,dem,demspr,abcdmspr
A=ec A! n@4 B=pqrs A=bcde A! B!|ec,ecn,bcnde,bcndepqrs
A%abe A! A%abd A! B=psq A%abde A! B! B~|abe,abd,abde,abdepsq,abde
A=cb A! A=abd n@6 B%rsqp A! B!|cb,cbn,abnd,abndrsqp
A=dbace A! n@6 A=da B=p/qrst A=cbde m@1 A! B=_/qrs B!|dbace,dbacen,dmbacen,mcbden,mcbdenqrs
A=abecd A! n@2 A=abde B=spqt A! B!|abecd,abnecd,abnde,abndespqt
A=cd A! B%prs A=debc n@8 A=ce B%rsqp n@- n@5 A! B!|cd,cdn,cd,cdn,cne,cnersqp
A=acd A! A=acb m@- A! n@2 m@- B=- B!|acd,acd,acb,acnb,acnb,acnb
A=abc A! B%prs B! B%pqrs A=ace B! n@- m@0 A=d A! n@8|abc,abcprs,abcpqrs,abcpqrs,mabcpqrs,mpqrsd,mpqrsdn
A=bcd A! A=dcb B=rs n@3 B! m@0 A!|bcd,bcdn,bcdnrs,mbcdnrs,mdnrscb
A=be A! B=prs B! B~ n@3 n@1 m@- A=abce A!|be,beprs,be,ben,bne,bne,abnce
A=dcea A! m@6 m@- n@0 m@- m@4 m@- B=prs/t B!|dcea,dceam,dcea,ndcea,ndcea,ndcema,ndcea,ndceaprst
A=bd A! m@- B%qstr A=cead m@1 A! B!|bd,bd,bmd,mcead,mceadqstr
A=abde A! n@3 B=_/trqp A=dceba A! B!|abde,abdne,dnceba,dncebatrqp
A=cbd A! m@2 A=abde B=rtq/p m@5 B! A!|cbd,cbmd,cbdm,cbdmrtqp,abdmrtqpe
A=bcde A! B=p/s A=bcde n@- B=_/pqrt B=qrst/_ A=bd B=p/srq B! A!|bcde,bcde,bcdepsrq,bdpsrq
A%debca A! m@5 B=rt A%bcd B! B=pqt B~ A!|debca,debcam,debcamrt,debcam,bcdm
A%bce A! m@5 n@2 A%bca B=pqrt A! B! A%abce n@7 B=pqrt B! A!|bce,bcem,bcnem,bcnam,bcnampqrt,bcampqrnt,bcampqrnt,abcmpqrnte
A=ebac A! A=bcd A! n@- A=be n@1 A! A=daec A=dbac A!|ebac,bcd,bcd,bncd,bne,dbnac
A=bcde A! B=rtpq B=prqst A=baec B! A!|bcde,bcdeprqst,baeprqstc
A%ac A! B=rst B! B=pqrst A%cde A%de B! A! A%ba A!|ac,acrst,acpqrst,depqrst,bapqrst
A%ade A! n@8 A%abc a@5 A! B=pqs B!|ade,aden,dena,bcna,bcnapqs
A%bce A! B=qts B!|bce,bceqts
A=ace A! n@- B=pqrst A=bcd B! B=sr A! B!|ace,ace,acepqrst,bcpqrstd,bcsdr
A=abce A! A=bdac B=p/t A=bcde n@- B! n@4 B=q/tp B! A!|abce,abce,abcept,abcenpt,abcentqp,bcdentqp
A=bedc A! B=pr A=bda A! B! B~ A=ce d@0 m@0 A!|bedc,bda,bdapr,bda,dba,mdba,mce
A=bcd A! m@8 B%tsqr A=ac m@5 A! B!|bcd,bcdm,bcdm,acm,acmtsqr
A=cbea A! B%q B! n@6 B%pqts A=abcde m@- A! A=abc B! A!|cbea,cbeaq,cbeaqn,cbeaqn,aqnbcde,apnbcdeqts,apnbcqts
A=ce A! A=abcd A=abce n@1 n@- n@8 B=pqr B! e> A!|ce,cne,ce,cen,cenpqr,cnpqr,abcnpqr
A%abde A! B?ptqs A%abcde A! B! m@- n@5|abde,abcde,abcde,abcde,abcden
A=bcd A! B=p/qst m@0 B! B~ A=abde A!|bcd,mbcd,mbcdpqst,mbcd,mabde
A=ace A! B=pqst m@- B! A=acde A!|ace,ace,acepqst,acdepqst
A=dbc A! A=de B=qpstr A! m@0 A=eac B! A!|dbc,de,mde,mdeqpstr,meqpstrac
A=edacb A! A=abc A=abd A=abcde n@1 A! m@-|edacb,endacb,nabcde,nabcde
A=abe A! A=abcde A! m@0 B=_/qps A=bde b> B! A!|abe,abcde,mabcde,macde,macdeqps,mdeqps
A%abde A! B=_/qpt B! A%ace B=_/sq A! q@7 B!|abde,abdeqpt,aceqpt,aceptq,acesq
A=ecd A! B?pqrst B=prq B!|ecd,ecdprq
A=bcd A! A=dea A=aed B=- n@4 A! B! A=bcde B=qtrp B! A!|bcd,bcdn,aedn,aedn,aednqtrp,bcdnqtrpe
A=de A! A=ab m@- B=qt B! A!|de,de,deqt,qtab
A%bdcae A! B=p/r m@6 B! m@6 B=p/qr m@7 B!|bdcae,bdcaem,bdcaempr,bdcaepmr,bdcaeprm,bdcaepqrm
A%ac A! m@8 B=pqrst/_ B! A%acde A! n@5 B~ m@-|ac,acm,acmpqrst,acmpqrstde,acmpqnrstde,acmnde,acnde
A=baedc A! n@6 B%trqps n@- m@- B!|baedc,baedcn,baedc,baedc,baedctrqps
A%b A! n@1 m@6 m@8 B=qrst n@4 B=prst A%ade m@2 B! A!|b,bn,bnm,bnm,bmn,bnm,bnmprst,anmprstde
A=acde A! A=edb A! A=aecd A! B=pqrst B!|acde,edb,aecd,aecdpqrst
A%ade A! B=rqts B! n@- A%dceb n@2 n@3 A! B=pqs B!|ade,aderqts,aderqts,adnerqts,adenrqts,dcenrqtsb,dcenpqsb
A=cbdae A! n@4 A=be m@- B=s/qrp B! n@- A=abde B=pr/s B=sr/qt A! B!|cbdae,cbdane,cbdane,cbdanesqrp,cbdaesqrp,abdesqrp,abdesqrt
A=ad A! A=abcde m@8 B%tsr A! B%trqs n@- A=bae m@0 B! A!|ad,adm,abcdme,abcdme,mabcde,mabcdetrqs,mbaetrqs
A=ace A! A=dbe m@0 A! m@1 B=qrt m@5 B! A=abcd A!|ace,mace,mdbe,dmbe,dbem,dbemqrt,abmqrtcd
A=abde A! m@2 B?qrst B! B=qrp B! B=- B! m@-|abde,abmde,abmde,abmdeqrp,abmde,abde
A=ade A! B?q B! B=_/qt n@3 B!|ade,ade,aden,adenqt
A%acbd A! n@6 B=pqrt B!|acbd,acbdn,acbdnpqrt
A%cbed A! A%ce A! m@8 B=r/_ B!|cbed,ce,cem,cemr
A=acde A! n@7 A=acd B=q/spt A=ac A! m@- B!|acde,acden,acn,acn,acnqspt
A=acde A! n@- m@1 n@0 A=cde A!|acde,acde,amcde,namcde,nmcde
A=bdcae A! A=ec B=tp n@5 B! n@5 A!|bdcae,bdcaen,bdcaentp,bdcaentp,entpc
A=abde A! n@8 B=pr/qs B! B=p/rs B!|abde,abden,abdenprqs,abdenprs
A%cebad A! B=pr/t A%abcde B! A%bde m@- a@6 A! A%acde A%bedc A%abd A!|cebad,cebadprt,cebadprt,cebdprat,bdeprt,abdprt
A=dcab A! B=_/r A=bc A! B!|dcab,bc,bcr
A=acdbe A! A=bde B=pstq m@- n@- B! B~ A!|acdbe,acdbe,acdbe,acdbepstq,acdbe,bde
A%abcde A! A%abde A%abde n@7 b> A! A%ad A!|abcde,abcden,acden,aden,an
A=acd A! m@- B=strp/_ m@0 A=abcde B! A!|acd,acd,macd,macdstrp,mabcdstrpe
A=ebd A! A=ac A=abe B=rs/p A=eab m@8 B! A!|ebd,ebdm,ebdmrsp,eabmrsp
A=eba A! A=abce n@6 B=tqr B=pqst n@4 B=tpsq B! A!|eba,eban,eban,ebantpsq,antpsqbce
A=bc A! A=acde n@1 n@5 n@5 B=r n@4 B! A!|bc,bnc,bcn,bcn,bcn,bcnr,acnrde
A=acde A! n@- n@4 n@- n@8 m@- A=cd A!|acde,acde,acden,acde,acden,acden,cdn
A=abcde A! m@- A=cd A=ebca B=- A! B!|abcde,abcde,ebca,ebca
A%dcb A! B=st A%ae A! m@2 A%dec B! A!|dcb,ae,aem,aemst,demstc
A=ace A! B=pqrst B! B=pst n@2 A=ade A! m@0 A=acde A! B!|ace,acepqrst,acnepqrst,andepqrst,mandepqrst,mancdepqrst,mancdepst
A%deabc A! n@4 m@- B%srp B!|deabc,deabnc,deabnc,deabncsrp
A=acd A! A=bc B=qst B! n@3 A!|acd,acdqst,acdnqst,bcnqst
A=e A! m@- n@- B=qst B! m@1 A=edcab A! A=abcde B=- A! B!|e,e,e,eqst,emqst,emqstdcab,mqstabcde,mabcde
A=cad A! n@7 A=bcde B%pqrt B! A!|cad,cadn,cadnpqrt,bcdnpqrte
A=abec A! A=ec B=pqrst B=qtps a@5 A=ecdb m@6 n@3 n@- n@5 B! A!|abec,beca,becam,becnam,becam,becamn,becamnqtps,ecmnqtpsdb
A=eadb A! B=st/_ m@1 A=bcde A=cbe m@0 m@0 B! B=_/ps n@1 B! A!|eadb,emadb,meadb,meadb,meadbst,mneadbst,mneadbps,mncbpse
A%ace A! n@- A%c A%acde B%prq B! A!|ace,ace,aceprq,acdprqe
A=eca A! A=bcde A=de n@3 A! m@- A=edbc B=_/pr A! B!|eca,ecan,den,den,endbc,endbcpr
A%bcae A! A%bace A! n@0 m@2 B=pqrs B!|bcae,bace,nbace,nbmace,nbmacepqrs
A=cead A! B%rs A=abd A=cabe A! B! A=ba n@1 A!|cead,cabe,cabers,cnabers,nbrsa
A=ab A! A=abcd A! m@0 A=caed A! n@7 A=dcbe n@5 A!|ab,abcd,mabcd,mcaed,mcaedn,mcaedn,mdncbe
A%cde A! m@0 A%abcd A! B=sqpr A%beac m@0 A! n@7 B! A%ad A!|cde,mcde,mabcd,mabcd,mbeac,mbeacn,mbeacnsqpr,madnsqpr
A%ab A! A%abcd n@7 B=pqs B! A!|ab,abn,abnpqs,abnpqscd
A=abce A! B%qtr A=daecb m@- B! B%qrst A! r@4 B!|abce,abce,abceqtr,daeqtrcb,daeqrtcb,daeqsrcbt
A=dae A! A=acedb A=bde n@8 n@- B%rt A! B!|dae,daen,dae,bde,bdert
A%bca A! n@- A%edbac B=prs B=q A! B!|bca,bca,edbac,edbacq
A=cab A! A=ac A! A=abde A!|cab,ac,abde
A=acd A! B=_/prqs A=bcd A! A=bcde B! B=st/rp B! A!|acd,bcd,bcdprqs,bcdrstp,bcdrstpe
A=debc A! m@7 A=abcde B?tqs B%pt A=acde A! m@5 B! B?sr B!|debc,debcm,acmde,acdem,acdempt,acdem
A=ae A! m@7 B=rqt A=abcde A! n@3 B! n@3|ae,aem,abcdem,abcndem,abcndemrqt,abcndemrqt
A%abcde A! A%acde B=tqpr A! A%deca n@6 A%be B=rsptq B! A!|abcde,acde,acden,acdenrsptq,benrsptq
A%bcde A! n@- B%ptr A%dba n@3 A! B! A%eba B%s n@5 B! A!|bcde,bcde,bcdne,dban,dbanptr,dbaptnr,dbasn,ebasn
A=aedb A! n@3 A=abce m@7 n@1 B=pq A! B!|aedb,aednb,aednbm,anedbm,anbmce,anbmcepq
A=bade A! A=bcd m@- n@8 n@1 A! A=ad B=- B! A!|bade,bade,baden,bnade,bncd,bncd,nad
A%abde A! B=qp/t B! A%cdeba B=_/p B! A!|abde,abdeqpt,abdep,cdebpa
A=cde A! A=cdae A! B=rstp/_ n@8 A=ade B! A!|cde,cdae,cdaen,cdaenrstp,adenrstp
A=bcde A! B=pqt m@- m@- B! A=acd A=e B~ A!|bcde,bcde,bcde,bcdepqt,bcde,e
A=bead A! m@5 A=abcde A! n@8 B=pst/_ B!|bead,beadm,abcdme,abcdmen,abcdmenpst
A=caeb A! A=daceb n@5 A=bdea B=sptr n@5 A! B! m@2 A=abcde B=pqst A! B!|caeb,caebn,caebn,bndea,bndeasptr,bnmdeasptr,nmasptrbcde,nmapqstbcde
A%abe A! n@6 B%sqp B%pqrst A%cae b> B%tsrq A! B!|abe,aben,aen,cen,centsrq
A=dbe A! B=qsp B! A=bae n@2 m@- m@2 A=abce A! n@2|dbe,dbeqsp,dbneqsp,dbneqsp,dbmneqsp,abmnceqsp,abnmceqsp
A=bde A! B=qs A=debac m@3 A! B! A=ebd B=prt B! A!|bde,bdem,dembac,dembacqs,dembacprt,embprtd
A%abcde A! m@5 A%db B=prt A%acbe B! n@0 A!|abcde,abcdem,abcdemprt,nabcdemprt,nacbemprt
A%ea A! n@7 A%ade A%cd n@1 A!|ea,ean,ena,cnd
A%abde A! B%qst B%tsprq B! B~ n@4|abde,abdetsprq,abde,abden
A=b A! B=pqr m@- n@- n@- A=ac m@- B! B?qrt B! A!|b,b,b,b,b,bpqr,b,ac
A=bcde A! B=qs/_ B! B~ m@1 n@2|bcde,bcdeqs,bcde,bmcde,bmncde
A=bcde A! A=abcd B=pqrt m@5 B! A!|bcde,bcdem,bcdempqrt,abcdmpqrt
A=bec A! B=qrs m@0 m@1 n@6 B=pr B!|bec,mbec,bmec,bmecn,bmecnpr
A=abd A! A=ba B=- A! A=ecdb m@4 B! A!|abd,ba,bam,bam,ecdbm
A=dcb A! B%tp B! B?rsq B!|dcb,dcbtp,dcb
A%cbead A! B%pqt m@2 n@- B! m@7 m@- n@- A%bdea A!|cbead,cbmead,cbmead,cbmeadpqt,cbeadpqmt,cbeadpqt,cbeadpqt,bdeapqt";
    }
}
